using System.Text.RegularExpressions;
using Apm.AnsibleTooling.Validation;

namespace Apm.AnsibleTooling.Tests;

/// <summary>Input checks of <c>POST /v1/validate</c> (ansible-integration.md §7.1, #17). Runs on the host and in CI.</summary>
public sealed class ValidateRequestValidatorTests
{
    [Fact]
    public void A_valid_request_has_no_errors() =>
        Assert.Empty(ValidateRequestValidator.Validate("---\n- hosts: web\n", ["web", "database"]));

    [Fact]
    public void Exactly_1_mib_of_utf8_is_accepted_one_byte_more_is_rejected()
    {
        // "ż" is 2 bytes in UTF-8: the limit counts bytes, not characters.
        var atLimit = new string('ż', ValidateRequestValidator.MaxYamlBytes / 2);
        var overLimit = atLimit + "x";

        Assert.Empty(ValidateRequestValidator.Validate(atLimit, ["web"]));
        Assert.Equal(["yaml"], ValidateRequestValidator.Validate(overLimit, ["web"]).Keys);
    }

    [Fact]
    public void Characters_are_not_the_unit_of_the_limit()
    {
        // Fewer than 1 048 576 characters, but more than 1 048 576 bytes.
        var yaml = new string('ż', (ValidateRequestValidator.MaxYamlBytes / 2) + 1);

        Assert.True(yaml.Length < ValidateRequestValidator.MaxYamlBytes);
        Assert.Equal(["yaml"], ValidateRequestValidator.Validate(yaml, ["web"]).Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Missing_or_empty_yaml_is_an_error(string? yaml) =>
        Assert.Equal(["yaml"], ValidateRequestValidator.Validate(yaml, ["web"]).Keys);

    [Fact]
    public void Yaml_with_an_unpaired_surrogate_is_an_error()
    {
        // Built at runtime: xUnit's serialization of theory data would replace a lone surrogate with U+FFFD.
        foreach (var yaml in new[] { "name: " + (char)0xD800, ((char)0xDC00).ToString(), "a" + (char)0xDBFF + "b" })
        {
            Assert.Equal(["yaml"], ValidateRequestValidator.Validate(yaml, ["web"]).Keys);
        }

        // A valid pair is fine.
        Assert.Empty(ValidateRequestValidator.Validate("name: 🚀", ["web"]));
    }

    [Fact]
    public void Missing_groups_is_an_error() =>
        Assert.Equal(["groups"], ValidateRequestValidator.Validate("x", null).Keys);

    // Finding 2 (defence in depth, §7.1): 1–10 distinct groups, like level 1 for validate.
    [Fact]
    public void An_empty_group_list_is_an_error() =>
        Assert.Equal(["groups"], ValidateRequestValidator.Validate("x", []).Keys);

    [Fact]
    public void Ten_groups_are_accepted_eleven_are_an_error()
    {
        var ten = Enumerable.Range(0, 10).Select(i => $"g{i}").ToArray();

        Assert.Empty(ValidateRequestValidator.Validate("x", ten));
        Assert.Equal(["groups"], ValidateRequestValidator.Validate("x", [.. ten, "g10"]).Keys);
    }

    [Fact]
    public void A_duplicate_group_is_an_error_with_its_index() =>
        Assert.Equal(["groups[2]"], ValidateRequestValidator.Validate("x", ["web", "database", "web"]).Keys);

    [Theory]
    [InlineData("")]
    [InlineData("Web")]
    [InlineData("1web")]
    [InlineData("_web")]
    [InlineData("web-servers")]
    [InlineData("web servers")]
    [InlineData("web\n")]
    [InlineData("web]\n[x")]
    [InlineData("web:database")]
    [InlineData("we*")]
    [InlineData("all")]
    [InlineData("ungrouped")]
    [InlineData("localhost")]
    [InlineData("wéb")]
    public void An_invalid_group_name_is_an_error_with_its_index(string group) =>
        Assert.Equal(["groups[1]"], ValidateRequestValidator.Validate("x", ["web", group]).Keys);

    [Fact]
    public void The_longest_group_name_is_63_characters()
    {
        Assert.Empty(ValidateRequestValidator.Validate("x", ["a" + new string('b', 62)]));
        Assert.Equal(["groups[0]"], ValidateRequestValidator.Validate("x", ["a" + new string('b', 63)]).Keys);
    }

    [Fact]
    public void Group_pattern_equals_the_schema_check()
    {
        var schema = FindReferenceSchema();
        if (schema is null)
        {
            Assert.True(AnsibleEnvironment.Available, "agent-docs/reference/schema.sql not found above " + AppContext.BaseDirectory);
            Assert.Skip("Inside the tooling image the repository (agent-docs/reference/schema.sql) is not available.");
        }

        var match = Regex.Match(
            File.ReadAllText(schema),
            @"host_groups_name_format\s+CHECK\s*\(\s*name\s*~\s*'(?<regex>[^']+)'\s+AND\s+name\s+NOT\s+IN\s*\((?<reserved>[^)]*)\)\s*\)");
        Assert.True(match.Success, "CHECK host_groups_name_format not found in schema.sql");

        Assert.Equal(ValidateRequestValidator.GroupNamePattern, match.Groups["regex"].Value);
        var reserved = match.Groups["reserved"].Value.Split(',').Select(s => s.Trim().Trim('\'')).Order(StringComparer.Ordinal);
        Assert.Equal(ValidateRequestValidator.ReservedGroupNames.Order(StringComparer.Ordinal), reserved);
    }

    private static string? FindReferenceSchema()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                var path = Path.Combine(dir.FullName, "agent-docs", "reference", "schema.sql");
                return File.Exists(path) ? path : null;
            }
        }

        return null;
    }
}
