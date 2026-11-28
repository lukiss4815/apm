-- Down part of the initial migration: drops all triggers, then all functions, BEFORE the tables are dropped
-- (apm_has_role has a SQL-standard body that depends on users, database.md §7).

DROP TRIGGER audit_events_immutable ON audit_events;
DROP TRIGGER reviews_immutable ON reviews;
DROP TRIGGER reviews_set_status ON reviews;
DROP TRIGGER reviews_check ON reviews;
DROP TRIGGER validation_runs_no_delete ON validation_runs;
DROP TRIGGER validation_runs_immutable ON validation_runs;
DROP TRIGGER validation_runs_check ON validation_runs;
DROP TRIGGER pvtg_group_active ON playbook_version_target_groups;
DROP TRIGGER pvtg_guard ON playbook_version_target_groups;
DROP TRIGGER playbook_tasks_guard ON playbook_tasks;
DROP TRIGGER playbook_versions_guard ON playbook_versions;
DROP TRIGGER playbooks_guard ON playbooks;
DROP TRIGGER host_groups_no_delete ON host_groups;
DROP TRIGGER host_groups_name_immutable ON host_groups;

DROP FUNCTION trg_reviews_set_status();
DROP FUNCTION trg_reviews_check();
DROP FUNCTION trg_validation_runs_no_delete();
DROP FUNCTION trg_validation_runs_check();
DROP FUNCTION trg_pvtg_group_active();
DROP FUNCTION trg_draft_children_guard();
DROP FUNCTION trg_playbook_versions_guard();
DROP FUNCTION trg_playbooks_guard();
DROP FUNCTION trg_host_groups_name_immutable();
DROP FUNCTION trg_immutable_row();
DROP FUNCTION apm_has_role(uuid, text);
DROP FUNCTION apm_sha256_hex(text);
