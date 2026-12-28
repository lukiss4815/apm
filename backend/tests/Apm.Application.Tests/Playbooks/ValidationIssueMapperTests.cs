using Apm.Application.Features.Playbooks;
using Apm.Application.Interfaces;
using Apm.Domain;

namespace Apm.Application.Tests.Playbooks;

/// <summary>Issue mapping of ansible-integration.md §6.4: line map → taskPosition / field, message fallback, rule, severity.</summary>
public sealed class ValidationIssueMapperTests
{
    // Task 1: lines 6–11 (params name on 9, state on 11); task 2: lines 12–15 (dest on 14).
    private static readonly IReadOnlyList<TaskLines> Lines =
    [
        new(1, 6, 11, new Dictionary<string, int> { ["name"] = 9, ["state"] = 11 }),
        new(2, 12, 15, new Dictionary<string, int> { ["dest"] = 14 }),
    ];

    private static ValidationIssueDto Lint(int? line, string message = "m", string rule = "r", string level = "error") =>
        ValidationIssueMapper.Map(new ToolFinding(line, 1, rule, message, level), ValidationTool.AnsibleLint, Lines);

    [Fact]
    public void Line_on_a_param_key_gives_the_task_position_and_the_field()
    {
        var issue = Lint(11, rule: "args[module]");

        Assert.Equal(new ValidationIssueDto(1, "state", "args[module]", "m", "error"), issue);
        Assert.Equal(2, Lint(14).TaskPosition);
        Assert.Equal("dest", Lint(14).Field);
    }

    [Theory]
    [InlineData(6, 1)]   // the "- name:" line of task 1
    [InlineData(10, 1)]  // inside task 1, not on a param key
    [InlineData(12, 2)]
    [InlineData(15, 2)]  // last line of task 2
    public void Line_inside_a_task_range_gives_its_1_based_position(int line, int position)
        => Assert.Equal(position, Lint(line).TaskPosition);

    [Theory]
    [InlineData(null)]
    [InlineData(1)]   // header / play keys
    [InlineData(5)]
    [InlineData(16)]  // after the last task
    public void Play_level_or_missing_line_has_no_task_and_no_field(int? line)
    {
        var issue = Lint(line, message: "value of state must be one of: present");

        Assert.Null(issue.TaskPosition);
        Assert.Null(issue.Field);
    }

    [Theory]
    [InlineData("value of state must be one of: absent, present, got: running", "state")]
    [InlineData("Unsupported parameters for (ansible.builtin.apt) module: pkg_name, foo. Supported parameters include: name", "pkg_name")]
    [InlineData("missing required arguments: dest", "dest")]
    [InlineData("missing required arguments: dest, src", "dest")]
    [InlineData("Commands should not change things if nothing needs doing.", null)]
    [InlineData("missing required arguments: {{ x }}", null)] // only a plain option name
    public void Field_falls_back_to_the_message_inside_a_task(string message, string? field)
        => Assert.Equal(field, Lint(10, message).Field);

    // #38: ansible-lint messages are "<rule text> (<finding text>)"; the rule text carries the option name.
    [Theory]
    [InlineData("value of state must be one of: absent, present, got: x (Task/Handler: value of other must be)", "state")]
    [InlineData("Unsupported parameters for (basic.py) module: pkg_name, foo. Supported parameters include: name (Task/Handler: Install)", "pkg_name")]
    [InlineData("missing required arguments: dest (Task/Handler: Copy it)", "dest")]
    [InlineData("missing required arguments: dest, src (Task/Handler: Copy it)", "dest")]
    [InlineData("Commands should not change things if nothing needs doing. (Task/Handler: Run it)", null)]
    public void Field_is_found_in_a_composed_lint_message(string message, string? field)
        => Assert.Equal(field, Lint(10, message, "args[module]").Field);

    [Fact]
    public void Param_key_line_wins_over_the_message()
        => Assert.Equal("name", Lint(9, "value of state must be one of: present").Field);

    [Theory]
    [InlineData("error", "error")]
    [InlineData("warning", "warning")]
    [InlineData("note", "warning")]
    [InlineData("none", "warning")]
    [InlineData("something-new", "error")] // fails closed
    public void Lint_severity_follows_the_sarif_level(string level, string severity)
        => Assert.Equal(severity, Lint(10, level: level).Severity);

    [Fact]
    public void Syntax_check_issues_are_errors_with_rule_syntax_check()
    {
        var issue = ValidationIssueMapper.Map(
            new ToolFinding(14, 3, "anything", "couldn't resolve module/action 'x.y.z'", "warning"),
            ValidationTool.SyntaxCheck,
            Lines);

        Assert.Equal(new ValidationIssueDto(2, "dest", "syntax-check", "couldn't resolve module/action 'x.y.z'", "error"), issue);
    }

    [Fact]
    public void Stored_json_keeps_every_property_and_round_trips()
    {
        var issues = new[] { new ValidationIssueDto(null, null, "syntax-check", "m", "error"), new ValidationIssueDto(2, "dest", "r", "n", "warning") };

        var json = ValidationRunMapping.ToJson(issues);

        Assert.Equal(
            """[{"taskPosition":null,"field":null,"rule":"syntax-check","message":"m","severity":"error"},{"taskPosition":2,"field":"dest","rule":"r","message":"n","severity":"warning"}]""",
            json.ToJsonString());
        var run = Domain.Entities.ValidationRun.Create(
            Guid.NewGuid(), ValidationTool.AnsibleLint, "26.11.0", false, json, "out", new string('a', 64), 5, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        Assert.Equal(issues, ValidationRunMapping.ToDto(run).Issues);
        Assert.Equal("ansible-lint", ValidationRunMapping.ToDto(run).Tool);
    }
}
