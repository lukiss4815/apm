-- Functions and triggers of the initial migration, copied verbatim from agent-docs/reference/schema.sql
-- (database.md §7). Applied after EF Core has created all tables. Keep in sync with schema.sql.

-- SHA-256 of a text encoded as UTF-8, lowercase hex (the backend computes it the same way)
CREATE FUNCTION apm_sha256_hex(t text) RETURNS text
LANGUAGE sql IMMUTABLE STRICT
RETURN encode(sha256(convert_to(t, 'UTF8')), 'hex');


CREATE FUNCTION apm_has_role(p_user uuid, p_role text) RETURNS boolean
LANGUAGE sql STABLE
RETURN EXISTS (SELECT 1 FROM users WHERE id = p_user AND p_role = ANY (roles));


-- =====================================================================
-- TRIGGERS – invariants
-- =====================================================================

-- shared function for append-only tables
CREATE FUNCTION trg_immutable_row() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'Rows of % are immutable', TG_TABLE_NAME USING ERRCODE = 'check_violation';
END;
$$;


-- Group name appears in approved YAML: it must never change.
CREATE FUNCTION trg_host_groups_name_immutable() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.name <> OLD.name THEN
        RAISE EXCEPTION 'Host group name is immutable' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END;
$$;

CREATE TRIGGER host_groups_name_immutable
    BEFORE UPDATE ON host_groups
    FOR EACH ROW EXECUTE FUNCTION trg_host_groups_name_immutable();

CREATE TRIGGER host_groups_no_delete
    BEFORE DELETE ON host_groups
    FOR EACH ROW EXECUTE FUNCTION trg_immutable_row();


-- Playbook archiving: not while a version is in review; archived playbooks stay archived.
CREATE FUNCTION trg_playbooks_guard() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Playbooks are archived, never deleted' USING ERRCODE = 'check_violation';
    END IF;
    IF OLD.is_archived AND NOT NEW.is_archived THEN
        RAISE EXCEPTION 'An archived playbook cannot be restored' USING ERRCODE = 'check_violation';
    END IF;
    IF NEW.is_archived AND NOT OLD.is_archived AND EXISTS (
           SELECT 1 FROM playbook_versions WHERE playbook_id = NEW.id AND status = 'InReview') THEN
        RAISE EXCEPTION 'Cannot archive a playbook with a version in review' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END;
$$;

CREATE TRIGGER playbooks_guard
    BEFORE UPDATE OR DELETE ON playbooks
    FOR EACH ROW EXECUTE FUNCTION trg_playbooks_guard();


-- Versions: roles, status transitions, immutability after submit.
CREATE FUNCTION trg_playbook_versions_guard() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    v_hash text;
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF OLD.status <> 'Draft' THEN
            RAISE EXCEPTION 'Only a Draft can be deleted (status is %)', OLD.status
                USING ERRCODE = 'check_violation';
        END IF;
        IF OLD.version_number = 1 THEN
            RAISE EXCEPTION 'Version 1 cannot be deleted; archive the playbook instead'
                USING ERRCODE = 'check_violation';
        END IF;
        RETURN OLD;
    END IF;

    IF TG_OP = 'INSERT' THEN
        IF NEW.status <> 'Draft' THEN
            RAISE EXCEPTION 'A new version must be a Draft' USING ERRCODE = 'check_violation';
        END IF;
        IF NOT apm_has_role(NEW.created_by, 'Author') THEN
            RAISE EXCEPTION 'Only users with the Author role can create versions'
                USING ERRCODE = 'check_violation';
        END IF;
        IF (SELECT is_archived FROM playbooks WHERE id = NEW.playbook_id) THEN
            RAISE EXCEPTION 'Cannot create a version of an archived playbook' USING ERRCODE = 'check_violation';
        END IF;
        RETURN NEW;
    END IF;

    IF NEW.playbook_id <> OLD.playbook_id
       OR NEW.version_number <> OLD.version_number
       OR NEW.created_by <> OLD.created_by
       OR NEW.parent_version_id IS DISTINCT FROM OLD.parent_version_id
       OR NEW.created_at <> OLD.created_at THEN
        RAISE EXCEPTION 'Version identity cannot change' USING ERRCODE = 'check_violation';
    END IF;

    IF OLD.status = 'Draft' THEN
        IF NEW.status = 'Draft' THEN
            RETURN NEW;                                            -- draft edit
        ELSIF NEW.status = 'InReview' THEN
            IF (SELECT is_archived FROM playbooks WHERE id = NEW.playbook_id) THEN
                RAISE EXCEPTION 'Cannot submit a version of an archived playbook'
                    USING ERRCODE = 'check_violation';
            END IF;
            IF NOT EXISTS (SELECT 1 FROM playbook_tasks WHERE version_id = NEW.id)
               OR NOT EXISTS (SELECT 1 FROM playbook_version_target_groups WHERE version_id = NEW.id) THEN
                RAISE EXCEPTION 'A submitted version needs at least one task and one target group'
                    USING ERRCODE = 'check_violation';
            END IF;
            -- the latest syntax-check AND the latest ansible-lint succeeded on EXACTLY this YAML
            v_hash := apm_sha256_hex(NEW.generated_yaml);
            IF (SELECT count(*) FROM (
                    SELECT DISTINCT ON (tool) tool, success, yaml_sha256
                    FROM validation_runs
                    WHERE version_id = NEW.id
                    ORDER BY tool, created_at DESC
                ) last_run
                WHERE last_run.success AND last_run.yaml_sha256 = v_hash) <> 2 THEN
                RAISE EXCEPTION 'No successful validation (syntax-check and ansible-lint) for the current YAML'
                    USING ERRCODE = 'check_violation';
            END IF;
            RETURN NEW;
        END IF;
    ELSIF NEW.status = OLD.status THEN
        RAISE EXCEPTION 'A version in status % is immutable', OLD.status USING ERRCODE = 'check_violation';
    ELSIF OLD.status = 'InReview' AND NEW.status IN ('Approved', 'Rejected') THEN
        IF NOT EXISTS (SELECT 1 FROM reviews WHERE version_id = NEW.id AND decision = NEW.status) THEN
            RAISE EXCEPTION 'Status % can only be set by adding a review', NEW.status
                USING ERRCODE = 'check_violation';
        END IF;
        IF NEW.become IS DISTINCT FROM OLD.become
           OR NEW.gather_facts IS DISTINCT FROM OLD.gather_facts
           OR NEW.generated_yaml IS DISTINCT FROM OLD.generated_yaml
           OR NEW.submitted_at IS DISTINCT FROM OLD.submitted_at
           OR NEW.updated_at IS DISTINCT FROM OLD.updated_at THEN
            RAISE EXCEPTION 'A submitted version is immutable' USING ERRCODE = 'check_violation';
        END IF;
        RETURN NEW;
    END IF;

    RAISE EXCEPTION 'Invalid status transition: % -> %', OLD.status, NEW.status
        USING ERRCODE = 'check_violation';
END;
$$;

CREATE TRIGGER playbook_versions_guard
    BEFORE INSERT OR UPDATE OR DELETE ON playbook_versions
    FOR EACH ROW EXECUTE FUNCTION trg_playbook_versions_guard();


-- Tasks and target groups can change only while the version is a Draft.
CREATE FUNCTION trg_draft_children_guard() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    v_status text;
BEGIN
    SELECT status INTO v_status FROM playbook_versions
    WHERE id = CASE WHEN TG_OP = 'DELETE' THEN OLD.version_id ELSE NEW.version_id END;

    -- during a cascading delete of a draft the version row is already gone (v_status IS NULL)
    IF v_status IS NOT NULL AND v_status <> 'Draft' THEN
        RAISE EXCEPTION 'Children of a version in status % are immutable', v_status
            USING ERRCODE = 'check_violation';
    END IF;
    IF TG_OP = 'UPDATE' AND NEW.version_id <> OLD.version_id THEN
        RAISE EXCEPTION 'Rows cannot move to another version' USING ERRCODE = 'check_violation';
    END IF;
    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
END;
$$;

CREATE TRIGGER playbook_tasks_guard
    BEFORE INSERT OR UPDATE OR DELETE ON playbook_tasks
    FOR EACH ROW EXECUTE FUNCTION trg_draft_children_guard();

CREATE TRIGGER pvtg_guard
    BEFORE INSERT OR UPDATE OR DELETE ON playbook_version_target_groups
    FOR EACH ROW EXECUTE FUNCTION trg_draft_children_guard();

-- an archived group cannot be newly selected (existing versions keep it)
CREATE FUNCTION trg_pvtg_group_active() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF (SELECT is_archived FROM host_groups WHERE id = NEW.group_id) THEN
        RAISE EXCEPTION 'Host group is archived' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END;
$$;

CREATE TRIGGER pvtg_group_active
    BEFORE INSERT ON playbook_version_target_groups
    FOR EACH ROW EXECUTE FUNCTION trg_pvtg_group_active();


-- Validation results: only for a Draft, only by its author; then immutable.
CREATE FUNCTION trg_validation_runs_check() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    v_status text;
    v_author uuid;
BEGIN
    SELECT status, created_by INTO v_status, v_author FROM playbook_versions WHERE id = NEW.version_id;
    IF v_status <> 'Draft' OR NEW.created_by <> v_author THEN
        RAISE EXCEPTION 'Only the author can validate a Draft' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END;
$$;

CREATE TRIGGER validation_runs_check
    BEFORE INSERT ON validation_runs
    FOR EACH ROW EXECUTE FUNCTION trg_validation_runs_check();

CREATE TRIGGER validation_runs_immutable
    BEFORE UPDATE ON validation_runs
    FOR EACH ROW EXECUTE FUNCTION trg_immutable_row();

-- Runs are deleted only together with their (Draft) version: during the cascading
-- delete the version row is already gone. Any other DELETE is rejected, so the
-- evidence behind a submitted version can never be removed.
CREATE FUNCTION trg_validation_runs_no_delete() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM playbook_versions WHERE id = OLD.version_id) THEN
        RAISE EXCEPTION 'Validation runs are deleted only together with their Draft'
            USING ERRCODE = 'check_violation';
    END IF;
    RETURN OLD;
END;
$$;

CREATE TRIGGER validation_runs_no_delete
    BEFORE DELETE ON validation_runs
    FOR EACH ROW EXECUTE FUNCTION trg_validation_runs_no_delete();


-- Review: Reviewer role, not the version author, version InReview;
-- the decision sets the version status in the same transaction. Reviews are final.
CREATE FUNCTION trg_reviews_check() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    v_status     text;
    v_created_by uuid;
BEGIN
    SELECT status, created_by INTO v_status, v_created_by
    FROM playbook_versions WHERE id = NEW.version_id FOR UPDATE;

    IF v_status IS DISTINCT FROM 'InReview' THEN
        RAISE EXCEPTION 'Only a version in review can be reviewed (status is %)', v_status
            USING ERRCODE = 'check_violation';
    END IF;
    IF NEW.reviewer_id = v_created_by THEN
        RAISE EXCEPTION 'The author cannot review their own version' USING ERRCODE = 'check_violation';
    END IF;
    IF NOT apm_has_role(NEW.reviewer_id, 'Reviewer') THEN
        RAISE EXCEPTION 'Only users with the Reviewer role can review' USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END;
$$;

CREATE TRIGGER reviews_check
    BEFORE INSERT ON reviews
    FOR EACH ROW EXECUTE FUNCTION trg_reviews_check();

CREATE FUNCTION trg_reviews_set_status() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    UPDATE playbook_versions SET status = NEW.decision WHERE id = NEW.version_id;
    RETURN NULL;
END;
$$;

CREATE TRIGGER reviews_set_status
    AFTER INSERT ON reviews
    FOR EACH ROW EXECUTE FUNCTION trg_reviews_set_status();

CREATE TRIGGER reviews_immutable
    BEFORE UPDATE OR DELETE ON reviews
    FOR EACH ROW EXECUTE FUNCTION trg_immutable_row();

CREATE TRIGGER audit_events_immutable
    BEFORE UPDATE OR DELETE ON audit_events
    FOR EACH ROW EXECUTE FUNCTION trg_immutable_row();
