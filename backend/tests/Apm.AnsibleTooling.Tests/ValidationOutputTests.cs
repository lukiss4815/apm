using System.Text;
using Apm.AnsibleTooling.Validation;

namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// Output handling of ansible-integration.md §6.1, §6.2 and §7.2: sanitizing before truncating, syntax-check issue
/// parsing and SARIF parsing. The sample outputs were captured from ansible-core 2.22.0 / ansible-lint 26.11.0 in the
/// tooling image (with the work directory /work/1b2c…). Runs on the host and in CI.
/// </summary>
public sealed class ValidationOutputTests
{
    private const string WorkDir = "/work/1b2c3d4e-0000-4000-8000-000000000001";

    /// <summary>Real syntax-check output for an unknown module (exit 4).</summary>
    private const string UnknownModuleOutput =
        "[WARNING]: provided hosts list is empty, only localhost is available. Note that the implicit localhost does not match 'all'\n" +
        "[ERROR]: couldn't resolve module/action 'ansible.builtin.nope'. This often indicates a misspelling, missing collection, or incorrect module path.\n" +
        "Origin: " + WorkDir + "/playbook.yml:7:7\n" +
        "\n" +
        "5   gather_facts: true\n" +
        "6   tasks:\n" +
        "7     - name: !unsafe \"bad\"\n" +
        "        ^ column 7\n" +
        "\n";

    /// <summary>Real syntax-check output for broken YAML (exit 4).</summary>
    private const string YamlErrorOutput =
        "[WARNING]: provided hosts list is empty, only localhost is available. Note that the implicit localhost does not match 'all'\n" +
        "[ERROR]: YAML parsing failed: While scanning a quoted scalar found unexpected end of stream.\n" +
        "Origin: " + WorkDir + "/playbook.yml:7:1\n" +
        "\n" +
        "(source not shown: file truncated)\n" +
        "\n";

    /// <summary>Real ansible-lint SARIF for a command task without changed_when (exit 2).</summary>
    private const string NoChangedWhenSarif =
        """{"$schema": "https://schemastore.azurewebsites.net/schemas/json/sarif-2.1.0-rtm.5.json", "version": "2.1.0", "runs": [{"tool": {"driver": {"name": "ansible-lint", "version": "26.11.0", "informationUri": "https://github.com/ansible/ansible-lint", "rules": [{"id": "no-changed-when", "name": "no-changed-when", "shortDescription": {"text": "Commands should not change things if nothing needs doing."}, "defaultConfiguration": {"level": "error"}, "help": {"text": ""}, "helpUri": "https://docs.ansible.com/projects/lint/rules/no-changed-when/", "properties": {"tags": ["command-shell", "idempotency"]}}]}}, "columnKind": "utf16CodeUnits", "results": [{"ruleId": "no-changed-when", "level": "error", "message": {"text": "Task/Handler: Run it"}, "locations": [{"physicalLocation": {"artifactLocation": {"uri": "playbook.yml", "uriBaseId": "SRCROOT"}, "region": {"startLine": 7}}}]}], "originalUriBaseIds": {"SRCROOT": {"uri": "file:///work/1b2c3d4e-0000-4000-8000-000000000001/"}}}]}""";

    // --- sanitizing

    [Fact]
    public void Work_paths_become_relative()
    {
        var text = $"Origin: {WorkDir}/playbook.yml:7:7 | file://{WorkDir}/playbook.yml | {WorkDir}/inventory.ini | file://{WorkDir}/ | cd {WorkDir}";

        var sanitized = OutputSanitizer.Sanitize(text, WorkDir);

        Assert.Equal("Origin: playbook.yml:7:7 | playbook.yml | inventory.ini |  | cd .", sanitized);
        Assert.DoesNotContain("/work", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void Sarif_base_uri_is_sanitized() =>
        Assert.DoesNotContain("/work", OutputSanitizer.Sanitize(NoChangedWhenSarif, WorkDir), StringComparison.Ordinal);

    [Fact]
    public void Output_is_truncated_to_256_kb_after_sanitizing_so_no_partial_path_remains()
    {
        // The path starts just below the 256 KB boundary: truncating first would leave "/work/1b2c…" cut off.
        var prefix = new string('x', OutputSanitizer.MaxOutputBytes - 10);
        var text = prefix + WorkDir + "/playbook.yml:1:1\n" + new string('y', 1000);

        var result = OutputSanitizer.SanitizeAndTruncate(text, WorkDir);

        Assert.Equal(OutputSanitizer.MaxOutputBytes, Encoding.UTF8.GetByteCount(result));
        Assert.DoesNotContain("/work", result, StringComparison.Ordinal);
        Assert.EndsWith("playbook.y", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Truncation_never_splits_a_multi_byte_character_or_a_surrogate_pair()
    {
        var text = new string('a', 9) + "🚀🚀";

        Assert.Equal(new string('a', 9), OutputSanitizer.Truncate(text, 12));
        Assert.Equal(new string('a', 9) + "🚀", OutputSanitizer.Truncate(text, 13));
        Assert.Equal("ż", OutputSanitizer.Truncate("żż", 3));
        Assert.Equal("short", OutputSanitizer.Truncate("short", 100));
    }

    // --- syntax-check issues

    [Fact]
    public void Syntax_check_error_and_origin_become_one_issue_warnings_are_ignored()
    {
        var issue = Assert.Single(SyntaxCheckOutputParser.Parse(OutputSanitizer.Sanitize(UnknownModuleOutput, WorkDir), failed: true));

        Assert.Equal(7, issue.Line);
        Assert.Equal(7, issue.Column);
        Assert.Equal("syntax-check", issue.Rule);
        Assert.Equal("error", issue.Level);
        Assert.Equal(
            "couldn't resolve module/action 'ansible.builtin.nope'. This often indicates a misspelling, missing collection, or incorrect module path.",
            issue.Message);
    }

    [Fact]
    public void Yaml_error_is_an_issue_with_its_line()
    {
        var issue = Assert.Single(SyntaxCheckOutputParser.Parse(OutputSanitizer.Sanitize(YamlErrorOutput, WorkDir), failed: true));

        Assert.Equal((7, 1), (issue.Line, issue.Column));
        Assert.StartsWith("YAML parsing failed", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_origin_outside_the_playbook_has_no_line_and_a_continued_message_is_kept()
    {
        const string output = "[ERROR]: first line\nsecond line\nOrigin: inventory.ini:3:1\n[ERROR]: no origin\n\n";

        var issues = SyntaxCheckOutputParser.Parse(output, failed: true);

        Assert.Collection(
            issues,
            i => Assert.Equal((null, null, "first line\nsecond line"), (i.Line, i.Column, i.Message)),
            i => Assert.Equal((null, null, "no origin"), (i.Line, i.Column, i.Message)));
    }

    // Finding 6: blank lines before Origin, and message lines starting with '[', do not lose the location.
    [Fact]
    public void An_origin_after_blank_lines_still_locates_the_issue()
    {
        var issue = Assert.Single(SyntaxCheckOutputParser.Parse("[ERROR]: first\nsecond\n\n\nOrigin: playbook.yml:7:7\n\n7 - name: x\n", failed: true));

        Assert.Equal((7, 7, "first\nsecond"), (issue.Line, issue.Column, issue.Message));
    }

    [Fact]
    public void A_message_line_starting_with_a_bracket_is_part_of_the_message()
    {
        var issue = Assert.Single(SyntaxCheckOutputParser.Parse("[ERROR]: bad value\n[1, 2] is not allowed\nOrigin: playbook.yml:3:1\n", failed: true));

        Assert.Equal((3, 1, "bad value\n[1, 2] is not allowed"), (issue.Line, issue.Column, issue.Message));
    }

    [Fact]
    public void A_following_warning_or_error_ends_the_message()
    {
        var issues = SyntaxCheckOutputParser.Parse(
            "[ERROR]: one\n[WARNING]: noise\nOrigin: playbook.yml:9:1\n[ERROR]: two\n\n[DEPRECATION WARNING]: x\n", failed: true);

        // A warning ends "one" (its origin is not attached to it); "two" has no origin.
        Assert.Collection(
            issues,
            i => Assert.Equal((null, "one"), (i.Line, i.Message)),
            i => Assert.Equal((null, "two"), (i.Line, i.Message)));
    }

    [Fact]
    public void A_failed_run_without_an_error_line_still_has_one_issue_a_passing_run_has_none()
    {
        Assert.Equal(SyntaxCheckOutputParser.FallbackMessage, Assert.Single(SyntaxCheckOutputParser.Parse("something\n", failed: true)).Message);
        Assert.Empty(SyntaxCheckOutputParser.Parse("[WARNING]: provided hosts list is empty\n\nplaybook: playbook.yml\n", failed: false));
    }

    // --- SARIF

    [Fact]
    public void Sarif_results_become_issues()
    {
        Assert.True(SarifParser.TryParse(NoChangedWhenSarif, out var issues));

        var issue = Assert.Single(issues);
        Assert.Equal((7, (int?)null, "no-changed-when", "Commands should not change things if nothing needs doing. (Task/Handler: Run it)", "error"), (issue.Line, issue.Column, issue.Rule, issue.Message, issue.Level));
    }

    // #38: what the rule wants (shortDescription) + what ansible-lint says about the finding; never empty or repeated.
    [Theory]
    [InlineData("Task/Handler: A", "Do this.", "Do this. (Task/Handler: A)")]
    [InlineData(" Task/Handler: A ", " Do this.\n", "Do this. (Task/Handler: A)")]
    [InlineData("Task/Handler: A", null, "Task/Handler: A")]
    [InlineData("Task/Handler: A", "", "Task/Handler: A")]
    [InlineData("Task/Handler: A", " \n", "Task/Handler: A")]
    [InlineData(null, "Do this.", "Do this.")]
    [InlineData(" ", "Do this.", "Do this.")]
    [InlineData(null, null, "")]
    [InlineData("Do this.", "Do this.", "Do this.")]
    [InlineData("do THIS.", "Do this.", "do THIS.")]
    [InlineData("Do this. In task A", "Do this.", "Do this. In task A")]
    [InlineData("Do this", "Do this.", "Do this.")]
    public void The_message_is_the_rule_text_and_the_finding_text_once(string? text, string? ruleText, string expected) =>
        Assert.Equal(expected, SarifParser.ComposeMessage(text, ruleText, ruleTextApplies: true));

    [Theory]
    [InlineData("\"rules\": [{\"id\": \"other\", \"shortDescription\": {\"text\": \"Wrong rule.\"}}]")] // unknown rule
    [InlineData("\"rules\": [{\"id\": \"r\"}]")]
    [InlineData("\"rules\": [{\"id\": \"r\", \"shortDescription\": null}]")]
    [InlineData("\"rules\": [{\"id\": \"r\", \"shortDescription\": {}}]")]
    [InlineData("\"rules\": [{\"id\": \"r\", \"shortDescription\": {\"text\": 7}}]")]
    [InlineData("\"rules\": [{\"id\": \"r\", \"shortDescription\": {\"text\": \"  \"}}]")]
    [InlineData("\"rules\": [1, null, {\"id\": 5}]")]
    [InlineData("\"rules\": {}")]
    [InlineData("\"name\": \"x\"")]
    public void Without_a_usable_rule_text_the_message_stays_as_it_is(string driver)
    {
        var sarif = "{\"runs\": [{\"tool\": {\"driver\": {" + driver + "}}, \"results\": [{\"ruleId\": \"r\", \"message\": {\"text\": \"Task/Handler: A\"}}]}]}";

        Assert.True(SarifParser.TryParse(sarif, out var issues));
        Assert.Equal("Task/Handler: A", Assert.Single(issues).Message);
    }

    // SARIF has one shortDescription per rule: the message of its first finding. It must not explain another finding.
    [Theory]
    [InlineData("command-instead-of-module", "curl used in place of get_url or uri module", "Task/Handler: B")]
    [InlineData("some-new-rule", "Text of the first finding", "Task/Handler: B")]
    [InlineData("package-latest", "Package installs should not use latest.", "Package installs should not use latest. (Task/Handler: B)")]
    public void A_later_finding_gets_the_rule_text_only_when_it_is_constant(string rule, string ruleText, string second)
    {
        var sarif = $$$"""{"runs": [{"tool": {"driver": {"rules": [{"id": "{{{rule}}}", "shortDescription": {"text": "{{{ruleText}}}"}}]}}, "results": [{"ruleId": "{{{rule}}}", "message": {"text": "Task/Handler: A"}}, {"ruleId": "{{{rule}}}", "message": {"text": "Task/Handler: B"}}]}]}""";

        Assert.True(SarifParser.TryParse(sarif, out var issues));
        Assert.Equal([$"{ruleText} (Task/Handler: A)", second], issues.Select(i => i.Message));
    }

    // Finding 1: a location in another file than the playbook gives no line, as for syntax-check origins.
    [Theory]
    [InlineData("""{"artifactLocation": {"uri": ".ansible-lint"}, "region": {"startLine": 3, "startColumn": 2}}""")]
    [InlineData("""{"artifactLocation": {"uri": "roles/x/tasks/main.yml"}, "region": {"startLine": 3}}""")]
    [InlineData("""{"region": {"startLine": 3}}""")]
    public void A_sarif_location_outside_the_playbook_has_no_line(string physicalLocation)
    {
        var sarif = $$"""{"runs": [{"results": [{"ruleId": "r", "level": "error", "message": {"text": "m"}, "locations": [{"physicalLocation": {{physicalLocation}}}]}]}]}""";

        Assert.True(SarifParser.TryParse(sarif, out var issues));
        Assert.Equal(((int?)null, (int?)null, "r"), (issues[0].Line, issues[0].Column, issues[0].Rule));
    }

    [Fact]
    public void Sarif_level_defaults_to_warning_and_column_is_read()
    {
        const string sarif = """{"runs": [{"results": [{"ruleId": "name[casing]", "message": {"text": "m"}, "locations": [{"physicalLocation": {"artifactLocation": {"uri": "playbook.yml", "uriBaseId": "SRCROOT"}, "region": {"startLine": 3, "startColumn": 5}}}]}]}]}""";

        Assert.True(SarifParser.TryParse(sarif, out var issues));
        Assert.Equal((3, 5, "warning"), (issues[0].Line, issues[0].Column, issues[0].Level));
    }

    // B4b review finding 3: the API rejects an issue with an empty rule or level as an inconsistent response (503), so
    // the service must never send one for a result SARIF allows (ruleId is optional; level may be absent).
    [Theory]
    [InlineData("")]                                    // no ruleId
    [InlineData("\"ruleId\": null, ")]
    [InlineData("\"ruleId\": \"\", ")]
    [InlineData("\"ruleId\": \"  \", ")]
    [InlineData("\"ruleId\": 7, ")]                     // not a string
    public void A_result_without_a_rule_id_gets_the_ansible_lint_rule(string ruleId)
    {
        var sarif = "{\"runs\": [{\"results\": [{" + ruleId + "\"rule\": {\"id\": \"x\"}, \"level\": \"error\", \"message\": {\"text\": \"m\"}}]}]}";

        Assert.True(SarifParser.TryParse(sarif, out var issues));
        Assert.Equal(SarifParser.FallbackRule, Assert.Single(issues).Rule);
    }

    [Theory]
    [InlineData("\"level\": \"\", ")]
    [InlineData("\"level\": \"  \", ")]
    [InlineData("\"level\": null, ")]
    public void An_empty_level_gets_the_sarif_default(string level)
    {
        var sarif = "{\"runs\": [{\"results\": [{\"ruleId\": \"r\", " + level + "\"message\": {\"text\": \"m\"}}]}]}";

        Assert.True(SarifParser.TryParse(sarif, out var issues));
        Assert.Equal(SarifParser.DefaultLevel, Assert.Single(issues).Level);
    }

    [Theory]
    [InlineData("""{"runs": [{"tool": {}}]}""")]
    [InlineData("""{"runs": [{"results": []}]}""")]
    public void A_run_without_results_has_no_issues(string sarif)
    {
        Assert.True(SarifParser.TryParse(sarif, out var issues));
        Assert.Empty(issues);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"runs": []}""")]
    [InlineData("""{"runs": "x"}""")]
    [InlineData("""{"runs": [{"results": {}}]}""")]
    [InlineData("""{"runs": [{"results": [1]}]}""")]
    [InlineData("""{"runs": [{"results": [""")]
    public void Output_that_is_not_sarif_is_rejected(string sarif) =>
        Assert.False(SarifParser.TryParse(sarif, out _));
}
