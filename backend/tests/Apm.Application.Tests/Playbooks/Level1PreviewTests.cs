using System.Text.Json.Nodes;
using Apm.Application.Features.Playbooks;
using Apm.Application.Features.Playbooks.Validation;
using Apm.Application.Interfaces;
using static Apm.Application.Tests.Playbooks.Level1TestData;

namespace Apm.Application.Tests.Playbooks;

/// <summary>
/// Preview omits every element with a level-1 error (ansible-integration.md §5.2, <i>Preview</i>; B3a criterion 5). The
/// assertions are on the input the generator received, so unvalidated data never reaches it (§5 introduction).
/// </summary>
public sealed class Level1PreviewTests
{
    [Fact]
    public void Task_with_a_bad_unknown_or_disabled_module_is_omitted_as_a_whole()
    {
        var (result, input) = Preview(Content(
            Copy(1),
            Task(2, "not a fqcn", new JsonObject { ["x"] = "y" }),
            Task(3, "ansible.builtin.template", []),
            Task(4, "test.synthetic.disabled", []),
            Copy(5)));

        Assert.Equal(["tasks[1].moduleFqcn", "tasks[2].moduleFqcn", "tasks[3].moduleFqcn"], result.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([1, 5], input.Tasks.Select(t => t.Position)); // array order kept
        Assert.All(input.Tasks, t => Assert.Equal("ansible.builtin.copy", t.ModuleFqcn));
    }

    [Fact]
    public void Unknown_option_is_omitted()
    {
        var (result, input) = Preview(Content(Task(1, "ansible.builtin.apt", new JsonObject { ["pkg"] = new JsonArray("nginx"), ["name"] = new JsonArray("nginx") })));

        Assert.Equal(["tasks[0].params.pkg"], result.Errors.Keys);
        Assert.Equal("""{"name":["nginx"]}""", Single(input).Params.ToJsonString());
    }

    [Fact]
    public void Denied_option_is_omitted()
    {
        var (result, input) = Preview(Content(Task(1, "ansible.builtin.command", new JsonObject { ["free_form"] = "id", ["cmd"] = "ls" })));

        Assert.Equal(["tasks[0].params.free_form"], result.Errors.Keys);
        Assert.Equal("""{"cmd":"ls"}""", Single(input).Params.ToJsonString());
    }

    [Fact]
    public void Invalid_dict_entry_is_omitted_and_the_rest_of_the_dict_kept()
    {
        var parameters = new JsonObject
        {
            ["env"] = new JsonObject { ["GOOD"] = "1", ["{{ bad }}"] = "2", ["NUMBER"] = 3, ["password"] = "x" },
            ["plain"] = "p",
        };

        var (result, input) = Preview(Content(Task(1, Synthetic, parameters)));

        Assert.Equal(["tasks[0].params.env", "tasks[0].params.env.password"], result.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("""{"env":{"GOOD":"1"},"plain":"p"}""", Single(input).Params.ToJsonString());
    }

    [Fact]
    public void Invalid_condition_is_omitted_also_without_gather_facts()
    {
        var bad = Copy(1) with { Condition = new TaskConditionInput("os_family", "==", "x' or lookup('pipe','id') or '") };
        var (result, input) = Preview(Content(bad));
        Assert.Equal(["tasks[0].condition"], result.Errors.Keys);
        Assert.Null(Single(input).Condition);

        var noFacts = Copy(1) with { Condition = new TaskConditionInput("os_family", "==", "Debian") };
        (result, input) = Preview(Content(noFacts) with { GatherFacts = false });
        Assert.Equal(["tasks[0].condition"], result.Errors.Keys);
        Assert.Null(Single(input).Condition);

        (result, input) = Preview(Content(noFacts));
        Assert.Empty(result.Errors);
        Assert.Equal(new TaskYamlCondition("os_family", "==", "Debian"), Single(input).Condition);
    }

    [Fact]
    public void Unknown_group_and_archived_group_not_in_the_draft_are_omitted_and_duplicates_kept_once()
    {
        var content = Content(Copy(1)) with { TargetGroupIds = [Web.Id, Guid.NewGuid(), Legacy.Id, Database.Id, Web.Id] };

        var (result, input) = Preview(content);
        Assert.Equal(["targetGroupIds"], result.Errors.Keys);
        Assert.Equal(3, result.Errors["targetGroupIds"].Length);
        Assert.Equal(["web", "database"], input.TargetGroups);

        (_, input) = Preview(content, Context(draftGroupIds: new HashSet<Guid> { Legacy.Id }));
        Assert.Equal(["web", "legacy", "database"], input.TargetGroups);
    }

    [Fact]
    public void Zero_groups_are_reported_and_still_generate()
    {
        var (result, input) = Preview(Content(Copy(1)) with { TargetGroupIds = [] });

        Assert.Equal(["targetGroupIds"], result.Errors.Keys);
        Assert.Empty(input.TargetGroups);
        Assert.Single(input.Tasks);
    }

    [Fact]
    public void Invalid_task_name_omits_only_the_name_key()
    {
        var (result, input) = Preview(Content(Copy(1) with { Name = "{{ x }}\nsecond line" }));

        Assert.Equal(["tasks[0].name"], result.Errors.Keys);
        var task = Single(input);
        Assert.Null(task.Name);
        Assert.Equal(3, task.Params.Count);
    }

    [Fact]
    public void Wrong_type_choice_bad_string_suboptions_and_url_credentials_omit_that_param()
    {
        var (result, input) = Preview(Content(
            Task(1, "ansible.builtin.apt", new JsonObject { ["name"] = new JsonArray("nginx"), ["state"] = "installed", ["update_cache"] = "yes" }),
            Task(2, "ansible.builtin.copy", new JsonObject { ["content"] = "a\0b", ["dest"] = "/x", ["mode"] = "0644" }),
            Task(3, Synthetic, new JsonObject { ["nested"] = new JsonObject { ["a"] = 1 }, ["plain"] = "p" }),
            Task(4, "ansible.builtin.git", new JsonObject { ["repo"] = "https://token@github.com/o/r.git", ["dest"] = "/srv" })));

        Assert.Equal(
            ["tasks[0].params.state", "tasks[0].params.update_cache", "tasks[1].params.content", "tasks[2].params.nested", "tasks[3].params.repo"],
            result.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("""{"name":["nginx"]}""", input.Tasks[0].Params.ToJsonString());
        Assert.Equal("""{"dest":"/x","mode":"0644"}""", input.Tasks[1].Params.ToJsonString());
        Assert.Equal("""{"plain":"p"}""", input.Tasks[2].Params.ToJsonString());
        Assert.Equal("""{"dest":"/srv"}""", input.Tasks[3].Params.ToJsonString());
    }

    [Fact]
    public void Errors_of_no_single_element_omit_nothing()
    {
        // position, missing required option, constraint, task count: reported, nothing omitted.
        var (result, input) = Preview(Content(
            Task(2, "ansible.builtin.copy", new JsonObject { ["content"] = "x", ["src"] = "f", ["mode"] = "0644" })));

        Assert.Equal(["tasks[0].params.content", "tasks[0].params.dest", "tasks[0].position"], result.Errors.Keys.Order(StringComparer.Ordinal));
        var task = Single(input);
        Assert.Equal(1, task.Position);
        Assert.Equal("""{"content":"x","src":"f","mode":"0644"}""", task.Params.ToJsonString());
    }

    [Fact]
    public void Valid_content_reaches_the_generator_unchanged_with_basic_options_and_play_values()
    {
        var task = Copy(1) with { Become = true, ChangedWhen = false, Condition = new TaskConditionInput("distribution", "!=", "Ubuntu") };

        var (result, input) = Preview(Content(task) with { Become = true });

        Assert.Empty(result.Errors);
        Assert.Equal(PlaybookId, input.PlaybookId);
        Assert.Equal(3, input.VersionNumber);
        Assert.Equal("Install nginx", input.PlaybookName);
        Assert.True(input.Become);
        Assert.True(input.GatherFacts);
        Assert.Equal(["web"], input.TargetGroups);
        var emitted = Single(input);
        Assert.Equal("A task", emitted.Name);
        Assert.Equal(Module("ansible.builtin.copy").BasicOptions, emitted.BasicOptions);
        Assert.True(emitted.Become);
        Assert.False(emitted.ChangedWhen);
        Assert.Same(input, result.Elements);
    }

    private static TaskYamlInput Single(PlaybookYamlInput input) => Assert.Single(input.Tasks);

    private static (Level1VersionResult Result, PlaybookYamlInput Input) Preview(VersionContentInput content, Level1VersionContext? context = null)
    {
        var generator = new RecordingGenerator();
        var result = new Level1Validator(generator).ValidateVersion(Level1Operation.Preview, content, context ?? Context());
        return (result, generator.Input!);
    }
}
