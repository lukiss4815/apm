using static Apm.Infrastructure.Tests.Database.ScenarioDb;

namespace Apm.Infrastructure.Tests.Database;

/// <summary>
/// database.md §8 – every scenario runs against the migrated database AND reference/schema.sql. An ERR step asserts the
/// exact SQLSTATE and the constraint name (CHECK / unique) or the trigger message, so an unrelated failure such as a
/// NOT NULL violation (23502) can never satisfy it.
/// </summary>
public sealed class DatabaseBehaviourTests(PostgresFixture postgres)
{
    public static TheoryData<SchemaSource> Sources => [SchemaSource.Migrated, SchemaSource.Reference];

    private static readonly Guid Web = new("30000000-0000-0000-0000-000000000001");
    private static readonly Guid Db = new("30000000-0000-0000-0000-000000000002");
    private static readonly Guid Legacy = new("30000000-0000-0000-0000-000000000003");

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task Groups(SchemaSource source)
    {
        await using var db = await OpenAsync(postgres, source);
        const string insert = "INSERT INTO host_groups (id, name, created_by) VALUES";

        await db.Ok("create web", $"{insert} ('{Web}', 'web', '{Admin}')");
        await db.Ok("create db", $"{insert} ('{Db}', 'db', '{Admin}')");
        await db.Ok("create legacy", $"{insert} ('{Legacy}', 'legacy', '{Admin}')");
        await db.Err("name all", $"{insert} ('{Guid.NewGuid()}', 'all', '{Admin}')", Expected.Check("host_groups_name_format"));
        await db.Err("name {{x}}", $"{insert} ('{Guid.NewGuid()}', '{{{{x}}}}', '{Admin}')", Expected.Check("host_groups_name_format"));
        await db.Err("rename", $"UPDATE host_groups SET name = 'web2' WHERE id = '{Web}'", Expected.Trigger("Host group name is immutable"));
        await db.Ok("archive", $"UPDATE host_groups SET is_archived = true WHERE id = '{Legacy}'");
        await db.Err("delete", $"DELETE FROM host_groups WHERE id = '{Db}'", Expected.Trigger("Rows of host_groups are immutable"));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task Draft(SchemaSource source)
    {
        await using var db = await OpenAsync(postgres, source);
        var playbook = Guid.NewGuid();
        var v1 = Guid.NewGuid();
        var otherPlaybook = Guid.NewGuid();
        await db.CreateGroupAsync(Web, "web");
        await db.CreateGroupAsync(Legacy, "legacy");
        await db.ExecuteAsync($"UPDATE host_groups SET is_archived = true WHERE id = '{Legacy}'");

        await db.Ok("playbook by Author", $"INSERT INTO playbooks (id, owner_id, name) VALUES ('{playbook}', '{Author}', 'Install nginx')");
        await db.Ok("v1 by Author", DraftSql(v1, playbook, 1, Author));

        await db.CreatePlaybookAsync(otherPlaybook, Author);
        await db.Err(
            "version by Reviewer-only user",
            DraftSql(Guid.NewGuid(), otherPlaybook, 1, Reviewer),
            Expected.Trigger("Only users with the Author role can create versions"));

        await db.Err(
            "second Draft of the same playbook",
            DraftSql(Guid.NewGuid(), playbook, 2, Author2, v1),
            Expected.Unique("playbook_versions_one_draft_uq"));

        await db.Ok("target groups", TargetSql(v1, Web, 1));
        await db.Err("archived group as new target", TargetSql(v1, Legacy, 2), Expected.Trigger("Host group is archived"));

        await db.Err(
            "partial condition",
            TaskSql(Guid.NewGuid(), v1, 1, condition: "'os_family', NULL, NULL"),
            Expected.Check("playbook_tasks_when_complete"));
        await db.Err(
            "condition value with Jinja/lookup",
            TaskSql(Guid.NewGuid(), v1, 1, condition: $"'os_family', '==', {Lit("x' or lookup('pipe','id')")}"),
            Expected.Check("playbook_tasks_when_value_format"));
        await db.Ok("valid task", TaskSql(Guid.NewGuid(), v1, 1, condition: "'os_family', '==', 'Debian'"));

        await db.Err(
            "Draft with frozen YAML",
            $"UPDATE playbook_versions SET generated_yaml = '- hosts: web' WHERE id = '{v1}'",
            Expected.Check("playbook_versions_submitted_consistent"));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task Validation(SchemaSource source)
    {
        await using var db = await OpenAsync(postgres, source);
        var playbook = Guid.NewGuid();
        var v1 = Guid.NewGuid();
        var run = Guid.NewGuid();
        const string yaml = "- name: validated\n";
        await db.CreateGroupAsync(Web, "web");
        await db.CreatePlaybookAsync(playbook, Author);
        await db.CreateDraftAsync(v1, playbook, 1, Author);
        await db.AddTaskAsync(Guid.NewGuid(), v1, 1);
        await db.AddTargetAsync(v1, Web, 1);

        await db.Err(
            "run recorded by someone else",
            RunSql(Guid.NewGuid(), v1, Author2, "syntax-check", yaml),
            Expected.Trigger("Only the author can validate a Draft"));
        await db.Ok("syntax-check run by the author", RunSql(run, v1, Author, "syntax-check", yaml));
        await db.Ok("ansible-lint run by the author", RunSql(Guid.NewGuid(), v1, Author, "ansible-lint", yaml));
        await db.Err(
            "edit a run",
            $"UPDATE validation_runs SET success = false WHERE id = '{run}'",
            Expected.Trigger("Rows of validation_runs are immutable"));
        await db.Err(
            "delete a run of a Draft directly",
            $"DELETE FROM validation_runs WHERE id = '{run}'",
            Expected.Trigger("Validation runs are deleted only together with their Draft"));

        await db.ExecuteAsync(SubmitSql(v1, yaml));
        Assert.Equal("InReview", await db.StatusAsync(v1));
        await db.Err(
            "delete a run of a submitted version",
            $"DELETE FROM validation_runs WHERE id = '{run}'",
            Expected.Trigger("Validation runs are deleted only together with their Draft"));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task Submit(SchemaSource source)
    {
        await using var db = await OpenAsync(postgres, source);
        var playbook = Guid.NewGuid();
        var v1 = Guid.NewGuid();
        const string validatedYaml = "- name: validated\n  hosts: web\n";
        await db.CreateGroupAsync(Web, "web");
        await db.CreatePlaybookAsync(playbook, Author);
        await db.CreateDraftAsync(v1, playbook, 1, Author);
        await db.AddTaskAsync(Guid.NewGuid(), v1, 1);
        await db.AddTargetAsync(v1, Web, 1);
        await db.RecordPassingRunsAsync(v1, Author, validatedYaml);

        // The backend hash (C#) equals the database hash used by the submit trigger.
        Assert.Equal(Sha256(validatedYaml), await db.ScalarAsync<string>($"SELECT apm_sha256_hex({Lit(validatedYaml)})"));

        await db.Err(
            "YAML other than validated",
            SubmitSql(v1, validatedYaml + "# changed\n"),
            Expected.Trigger("No successful validation (syntax-check and ansible-lint) for the current YAML"));
        await db.Ok("validated YAML", SubmitSql(v1, validatedYaml));
        Assert.Equal("InReview", await db.StatusAsync(v1));

        var noTasksPlaybook = Guid.NewGuid();
        var noTasks = Guid.NewGuid();
        await db.CreatePlaybookAsync(noTasksPlaybook, Author);
        await db.CreateDraftAsync(noTasks, noTasksPlaybook, 1, Author);
        await db.AddTargetAsync(noTasks, Web, 1);
        await db.RecordPassingRunsAsync(noTasks, Author, validatedYaml);
        await db.Err(
            "submit with no tasks",
            SubmitSql(noTasks, validatedYaml),
            Expected.Trigger("A submitted version needs at least one task and one target group"));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task InReview(SchemaSource source)
    {
        await using var db = await OpenAsync(postgres, source);
        var playbook = Guid.NewGuid();
        var v1 = Guid.NewGuid();
        await db.CreateGroupAsync(Web, "web");
        await db.CreateGroupAsync(Db, "db");
        await db.CreatePlaybookAsync(playbook, Author);
        await db.CreateVersionInReviewAsync(v1, playbook, 1, Author, Web);

        await db.Err(
            "edit task",
            $"UPDATE playbook_tasks SET name = 'Changed' WHERE version_id = '{v1}'",
            Expected.Trigger("Children of a version in status InReview are immutable"));
        await db.Err(
            "change target groups",
            TargetSql(v1, Db, 2),
            Expected.Trigger("Children of a version in status InReview are immutable"));
        await db.Err(
            "archive playbook",
            $"UPDATE playbooks SET is_archived = true WHERE id = '{playbook}'",
            Expected.Trigger("Cannot archive a playbook with a version in review"));
        await db.Ok("new Draft v2 by another Author", DraftSql(Guid.NewGuid(), playbook, 2, Author2, v1));
        await db.Err(
            "set Approved by UPDATE",
            $"UPDATE playbook_versions SET status = 'Approved' WHERE id = '{v1}'",
            Expected.Trigger("Status Approved can only be set by adding a review"));
        Assert.Equal("InReview", await db.StatusAsync(v1));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task Review(SchemaSource source)
    {
        await using var db = await OpenAsync(postgres, source);
        await db.CreateGroupAsync(Web, "web");

        var byAdmin = Guid.NewGuid();
        var byReviewer = Guid.NewGuid();
        var byLead = Guid.NewGuid();
        var playbookA = Guid.NewGuid();
        var playbookB = Guid.NewGuid();
        var playbookC = Guid.NewGuid();
        await db.CreatePlaybookAsync(playbookA, Author);
        await db.CreatePlaybookAsync(playbookB, Author);
        await db.CreatePlaybookAsync(playbookC, Lead);
        await db.CreateVersionInReviewAsync(byAdmin, playbookA, 1, Author, Web);
        await db.CreateVersionInReviewAsync(byReviewer, playbookB, 1, Author, Web);
        await db.CreateVersionInReviewAsync(byLead, playbookC, 1, Lead, Web);
        var review = Guid.NewGuid();

        await db.Err(
            "review by Author-only user",
            ReviewSql(Guid.NewGuid(), byAdmin, Author2, "Approved"),
            Expected.Trigger("Only users with the Reviewer role can review"));
        await db.Ok("review by Admin+Author+Reviewer who is not the author", ReviewSql(Guid.NewGuid(), byAdmin, Admin, "Approved"));
        Assert.Equal("Approved", await db.StatusAsync(byAdmin));

        await db.Err(
            "reject without comment",
            ReviewSql(Guid.NewGuid(), byReviewer, Reviewer, "Rejected"),
            Expected.Check("reviews_reject_needs_comment"));
        await db.Err(
            "reject with a blank comment",
            ReviewSql(Guid.NewGuid(), byReviewer, Reviewer, "Rejected", "   "),
            Expected.Check("reviews_reject_needs_comment"));
        await db.Ok("approve by Reviewer", ReviewSql(review, byReviewer, Reviewer, "Approved"));
        Assert.Equal("Approved", await db.StatusAsync(byReviewer));

        await db.Err(
            "second review",
            ReviewSql(Guid.NewGuid(), byReviewer, Lead, "Rejected", "Too late"),
            Expected.Trigger("Only a version in review can be reviewed (status is Approved)"));
        await db.Err(
            "change decision",
            $"UPDATE reviews SET decision = 'Rejected', comment = 'No' WHERE id = '{review}'",
            Expected.Trigger("Rows of reviews are immutable"));
        await db.Err(
            "Approved -> Draft",
            $"UPDATE playbook_versions SET status = 'Draft', generated_yaml = NULL, submitted_at = NULL WHERE id = '{byReviewer}'",
            Expected.Trigger("Invalid status transition: Approved -> Draft"));
        await db.Err(
            "author approves own version",
            ReviewSql(Guid.NewGuid(), byLead, Lead, "Approved"),
            Expected.Trigger("The author cannot review their own version"));
        Assert.Equal("InReview", await db.StatusAsync(byLead));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task DeletionAndArchive(SchemaSource source)
    {
        await using var db = await OpenAsync(postgres, source);
        await db.CreateGroupAsync(Web, "web");
        var playbook = Guid.NewGuid();
        var v1 = Guid.NewGuid();
        var v2 = Guid.NewGuid();
        var v3 = Guid.NewGuid();
        await db.CreatePlaybookAsync(playbook, Author);
        await db.CreateVersionInReviewAsync(v1, playbook, 1, Author, Web);
        await db.ExecuteAsync(ReviewSql(Guid.NewGuid(), v1, Reviewer, "Approved"));
        await db.CreateVersionInReviewAsync(v2, playbook, 2, Author, Web, v1);
        await db.ExecuteAsync(ReviewSql(Guid.NewGuid(), v2, Reviewer, "Rejected", "Needs work"));
        await db.CreateDraftAsync(v3, playbook, 3, Author, v2);
        await db.AddTaskAsync(Guid.NewGuid(), v3, 1);
        await db.AddTaskAsync(Guid.NewGuid(), v3, 2, "Second task");
        await db.AddTargetAsync(v3, Web, 1);
        await db.RecordPassingRunsAsync(v3, Author, "- name: draft 3\n");

        await db.Err("delete approved version", $"DELETE FROM playbook_versions WHERE id = '{v1}'",
            Expected.Trigger("Only a Draft can be deleted (status is Approved)"));

        var otherPlaybook = Guid.NewGuid();
        var otherV1 = Guid.NewGuid();
        await db.CreatePlaybookAsync(otherPlaybook, Author);
        await db.CreateDraftAsync(otherV1, otherPlaybook, 1, Author);
        await db.Err("delete Draft v1", $"DELETE FROM playbook_versions WHERE id = '{otherV1}'",
            Expected.Trigger("Version 1 cannot be deleted; archive the playbook instead"));

        await db.Ok("delete Draft v3 (with tasks and runs)", $"DELETE FROM playbook_versions WHERE id = '{v3}'");
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM playbook_tasks WHERE version_id = '{v3}'"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM validation_runs WHERE version_id = '{v3}'"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM playbook_version_target_groups WHERE version_id = '{v3}'"));

        await db.Ok("archive playbook with nothing in review", $"UPDATE playbooks SET is_archived = true WHERE id = '{playbook}'");
        await db.Err("new version of archived playbook", DraftSql(Guid.NewGuid(), playbook, 4, Author, v2),
            Expected.Trigger("Cannot create a version of an archived playbook"));
        await db.Err("restore archived playbook", $"UPDATE playbooks SET is_archived = false WHERE id = '{playbook}'",
            Expected.Trigger("An archived playbook cannot be restored"));
        await db.Err("delete playbook", $"DELETE FROM playbooks WHERE id = '{playbook}'",
            Expected.Trigger("Playbooks are archived, never deleted"));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task Audit(SchemaSource source)
    {
        await using var db = await OpenAsync(postgres, source);
        var playbook = Guid.NewGuid();
        var auditEvent = Guid.NewGuid();
        await db.CreatePlaybookAsync(playbook, Author);
        const string insert = "INSERT INTO audit_events (id, actor_id, action, entity_type, entity_id, playbook_id) VALUES";

        await db.Ok("known action", $"{insert} ('{auditEvent}', '{Author}', 'playbook.created', 'playbook', '{playbook}', '{playbook}')");
        await db.Err(
            "unknown action",
            $"{insert} ('{Guid.NewGuid()}', '{Author}', 'playbook.executed', 'playbook', '{playbook}', '{playbook}')",
            Expected.Check("audit_events_action_valid"));
        await db.Err("update event", $"UPDATE audit_events SET action = 'playbook.updated' WHERE id = '{auditEvent}'",
            Expected.Trigger("Rows of audit_events are immutable"));
        await db.Err("delete event", $"DELETE FROM audit_events WHERE id = '{auditEvent}'",
            Expected.Trigger("Rows of audit_events are immutable"));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task Identity(SchemaSource source)
    {
        await using var db = await OpenAsync(postgres, source);
        const string insert = "INSERT INTO user_identities (id, user_id, issuer, subject) VALUES";
        const string otherIssuer = "https://other-idp.test/realms/apm";

        await db.Err(
            "same (issuer, subject) mapped to a second user",
            $"{insert} ('{Guid.NewGuid()}', '{Author2}', '{Issuer}', 'sub-author')",
            Expected.Unique("user_identities_issuer_subject_uq"));
        await db.Ok("different subject under the same issuer", $"{insert} ('{Guid.NewGuid()}', '{Author2}', '{Issuer}', 'sub-author2-second')");
        await db.Ok("same subject under a different issuer", $"{insert} ('{Guid.NewGuid()}', '{Author2}', '{otherIssuer}', 'sub-author')");

        Assert.Equal(Author, await db.ScalarAsync<Guid>(
            $"SELECT user_id FROM user_identities WHERE issuer = '{Issuer}' AND subject = 'sub-author'"));
        Assert.Equal(Author2, await db.ScalarAsync<Guid>(
            $"SELECT user_id FROM user_identities WHERE issuer = '{otherIssuer}' AND subject = 'sub-author'"));
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT count(*) FROM user_identities WHERE user_id = '{Author2}'"));
    }
}
