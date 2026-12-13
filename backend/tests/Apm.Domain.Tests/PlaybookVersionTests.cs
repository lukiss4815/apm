using System.Text.Json.Nodes;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Domain.Tests;

/// <summary>Domain behaviour of playbooks and versions (workflow.md §2, api.md §4, database.md §6).</summary>
public sealed class PlaybookVersionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid Author = Guid.NewGuid();
    private static readonly Guid G1 = Guid.NewGuid();
    private static readonly Guid G2 = Guid.NewGuid();
    private static readonly Guid G3 = Guid.NewGuid();

    private static TaskContent Task(string name, Guid? id = null, JsonObject? parameters = null, TaskCondition? condition = null) =>
        new(id, name, "ansible.builtin.command", parameters ?? new JsonObject { ["cmd"] = name }, condition, null, false);

    private static PlaybookVersion Draft(params Guid[] groups) => PlaybookVersion.CreateFirst(Guid.NewGuid(), Author, groups, Now);

    [Fact]
    public void First_version_is_a_draft_v1_with_the_default_settings_and_ordered_groups()
    {
        var version = Draft(G2, G1);

        Assert.Equal(1, version.VersionNumber);
        Assert.Equal(VersionStatus.Draft, version.Status);
        Assert.False(version.Become);
        Assert.True(version.GatherFacts);
        Assert.Null(version.ParentVersionId);
        Assert.Empty(version.Tasks);
        Assert.Equal([G2, G1], version.OrderedGroupIds);
        Assert.All(version.TargetGroups, g => Assert.Equal(version.Id, g.VersionId));
    }

    [Fact]
    public void Replace_content_diffs_groups_kept_rows_keep_their_instance_and_get_new_positions()
    {
        var version = Draft(G1, G2);
        var keptRow = version.TargetGroups.Single(g => g.GroupId == G2);

        var changes = version.ReplaceContent(true, false, [G2, G3], [], Now.AddMinutes(1));

        Assert.Equal([G2, G3], version.OrderedGroupIds);
        Assert.Same(keptRow, version.TargetGroups.Single(g => g.GroupId == G2));
        Assert.Equal(1, keptRow.Position);
        Assert.Equal(G3, Assert.Single(changes.AddedGroups).GroupId);
        Assert.DoesNotContain(version.TargetGroups, g => g.GroupId == G1);
        Assert.True(version.Become);
        Assert.False(version.GatherFacts);
        Assert.Equal(Now.AddMinutes(1), version.UpdatedAt);
    }

    [Fact]
    public void Replace_content_keeps_tasks_by_id_adds_new_ones_removes_the_rest_and_renumbers()
    {
        var version = Draft(G1);
        var first = version.ReplaceContent(false, true, [G1], [Task("A"), Task("B"), Task("C")], Now);
        Assert.Equal(3, first.AddedTasks.Count);
        var ids = version.OrderedTasks.Select(t => t.Id).ToArray();

        var second = version.ReplaceContent(false, true, [G1], [Task("New"), Task("C2", ids[2]), Task("A2", ids[0])], Now);

        var tasks = version.OrderedTasks;
        Assert.Equal(["New", "C2", "A2"], tasks.Select(t => t.Name));
        Assert.Equal([1, 2, 3], tasks.Select(t => t.Position));
        Assert.Equal(ids[2], tasks[1].Id);
        Assert.Equal(ids[0], tasks[2].Id);
        Assert.DoesNotContain(tasks, t => t.Id == ids[1]);
        Assert.Same(tasks[0], Assert.Single(second.AddedTasks));
        Assert.Empty(second.AddedGroups);
    }

    [Fact]
    public void Replace_content_rejects_foreign_or_repeated_task_ids_and_non_drafts()
    {
        var version = Draft(G1);
        version.ReplaceContent(false, true, [G1], [Task("A")], Now);
        var id = version.Tasks.Single().Id;

        Assert.Throws<ArgumentException>(() => version.ReplaceContent(false, true, [G1], [Task("X", Guid.NewGuid())], Now));
        Assert.Throws<ArgumentException>(() => version.ReplaceContent(false, true, [G1], [Task("A", id), Task("A", id)], Now));
        Assert.Throws<ArgumentException>(() => version.ReplaceContent(false, true, [G1, G1], [], Now));
    }

    [Fact]
    public void Task_content_and_condition_round_trip_and_params_are_copied()
    {
        var version = Draft(G1);
        var parameters = new JsonObject { ["cmd"] = "id" };
        version.ReplaceContent(false, true, [G1], [Task("A", parameters: parameters, condition: new TaskCondition("os_family", "==", "Debian"))], Now);
        parameters["cmd"] = "changed later";

        var task = version.Tasks.Single();
        Assert.Equal("""{"cmd":"id"}""", task.Params.ToJsonString());
        Assert.Equal(new TaskCondition("os_family", "==", "Debian"), task.Condition);
        Assert.Equal(("os_family", "==", "Debian"), (task.WhenFact, task.WhenOperator, task.WhenValue));
    }

    [Fact]
    public void Create_draft_from_copies_settings_tasks_and_active_groups_renumbered()
    {
        var source = Draft(G1, G2, G3);
        source.ReplaceContent(true, true, [G1, G2, G3], [Task("A", condition: new TaskCondition("distribution", "!=", "Ubuntu")), Task("B")], Now);
        var other = Guid.NewGuid();

        var draft = PlaybookVersion.CreateDraftFrom(source, 4, other, g => g != G2, Now.AddDays(1));

        Assert.Equal(4, draft.VersionNumber);
        Assert.Equal(source.Id, draft.ParentVersionId);
        Assert.Equal(source.PlaybookId, draft.PlaybookId);
        Assert.Equal(other, draft.CreatedBy);
        Assert.Equal(VersionStatus.Draft, draft.Status);
        Assert.True(draft.Become);
        Assert.Equal([G1, G3], draft.OrderedGroupIds);
        Assert.Equal([1, 2], draft.TargetGroups.OrderBy(g => g.Position).Select(g => g.Position));
        Assert.Equal(["A", "B"], draft.OrderedTasks.Select(t => t.Name));
        Assert.DoesNotContain(draft.Tasks, t => source.Tasks.Any(s => s.Id == t.Id));
        Assert.All(draft.Tasks, t => Assert.Equal(draft.Id, t.VersionId));
        Assert.Equal(source.OrderedTasks[0].Condition, draft.OrderedTasks[0].Condition);
        Assert.NotSame(source.OrderedTasks[0].Params, draft.OrderedTasks[0].Params);
    }

    [Fact]
    public void Playbook_update_reports_the_changed_fields_and_touches_updated_at_only_on_change()
    {
        var playbook = Playbook.Create(Author, "Name", "Desc", Now);

        Assert.Empty(playbook.Update("Name", "Desc", Now.AddMinutes(1)));
        Assert.Equal(Now, playbook.UpdatedAt);

        Assert.Equal(["description"], playbook.Update("Name", null, Now.AddMinutes(2)));
        Assert.Equal(Now.AddMinutes(2), playbook.UpdatedAt);
        Assert.Equal(["name", "description"], playbook.Update("New", "D", Now.AddMinutes(3)));
    }

    [Fact]
    public void Archived_playbook_rejects_changes()
    {
        var playbook = Playbook.Create(Author, "Name", null, Now);
        playbook.Archive(Now.AddMinutes(1));

        Assert.True(playbook.IsArchived);
        Assert.Throws<InvalidOperationException>(() => playbook.Update("X", null, Now));
        Assert.Throws<InvalidOperationException>(() => playbook.Touch(Now));
        Assert.Throws<InvalidOperationException>(() => playbook.Archive(Now));
    }

    [Fact]
    public void Submit_freezes_yaml_and_submission_time_together_and_keeps_updated_at()
    {
        var version = PlaybookVersion.CreateFirst(Guid.NewGuid(), Author, [G1], Now);

        version.Submit("--- yaml", Now.AddMinutes(5));

        Assert.Equal(VersionStatus.InReview, version.Status);
        Assert.Equal("--- yaml", version.GeneratedYaml);
        Assert.Equal(Now.AddMinutes(5), version.SubmittedAt);
        Assert.Equal(Now, version.UpdatedAt);
        Assert.Throws<InvalidOperationException>(() => version.Submit("--- yaml", Now)); // no longer a Draft
    }

    [Fact]
    public void Submit_requires_yaml()
        => Assert.Throws<ArgumentException>(() => PlaybookVersion.CreateFirst(Guid.NewGuid(), Author, [G1], Now).Submit("", Now));

    [Fact]
    public void Validation_run_is_created_with_all_values_and_rejects_a_negative_duration()
    {
        var versionId = Guid.NewGuid();
        var run = ValidationRun.Create(versionId, ValidationTool.SyntaxCheck, "2.22.0", true, [], "playbook: playbook.yml", new string('a', 64), 12, Author, Now);

        Assert.Equal(versionId, run.VersionId);
        Assert.Equal(ValidationTool.SyntaxCheck, run.Tool);
        Assert.Equal("2.22.0", run.ToolVersion);
        Assert.True(run.Success);
        Assert.Equal(12, run.DurationMs);
        Assert.Equal(Now, run.CreatedAt);
        Assert.NotEqual(Guid.Empty, run.Id);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ValidationRun.Create(versionId, ValidationTool.AnsibleLint, null, true, [], "", new string('a', 64), -1, Author, Now));
    }
}
