using System.Text.Json.Nodes;
using Apm.Application.Interfaces;
using Apm.Infrastructure.Tests.Database;
using Apm.Infrastructure.Yaml;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Apm.Infrastructure.Tests.Yaml;

/// <summary>
/// D-17 (ansible-integration.md §5.2): the generator's classifier against how Ansible actually reads <c>!unsafe</c>
/// scalars. The fixture <c>backend/tests/Fixtures/yaml11-unsafe-resolution.json</c> was captured with Ansible's DataLoader
/// in the tooling image (an in-image test keeps it current); every value is checked here for the classifier and for the
/// form the generator emits.
/// </summary>
public sealed class Yaml11ResolutionTests
{
    private const string Fqcn = "ansible.builtin.debug";

    private static readonly JsonObject Fixture = JsonNode.Parse(
        File.ReadAllText(Path.Combine(RepositoryPaths.Root, "backend", "tests", "Fixtures", "yaml11-unsafe-resolution.json")))!.AsObject();

    public static TheoryData<int> Values => [.. Enumerable.Range(0, Fixture["values"]!.AsArray().Count)];

    [Fact]
    public void The_fixture_was_captured_with_the_pinned_ansible_core_and_covers_every_result()
    {
        Assert.Equal("2.22.0", Fixture["ansibleCore"]!.GetValue<string>());
        var results = Fixture["values"]!.AsArray().Select(v => Result(v!)).ToHashSet(StringComparer.Ordinal);
        Assert.Superset(new HashSet<string>(StringComparer.Ordinal) { "str", "bool", "null", "int", "float", "timestamp", "error" }, results);
        Assert.Equal(7, results.Count);
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void Every_style_of_a_value_is_read_the_same_way(int index)
    {
        var entry = Fixture["values"]![index]!;
        var results = entry["results"]!.AsObject().Select(r => r.Value!.GetValue<string>()).Distinct().ToList();

        Assert.True(results.Count == 1, $"{Describe(entry)}: styles differ: {entry["results"]!.ToJsonString()}");
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void The_classifier_matches_ansible_for_every_value(int index)
    {
        var entry = Fixture["values"]![index]!;
        var value = entry["value"]!.GetValue<string>();

        Assert.True(
            Yaml11Resolution.ResolvesAsNonString(value) == (Result(entry) != "str"),
            $"{Describe(entry)}: Ansible reads it as {Result(entry)}, the classifier says {(Yaml11Resolution.ResolvesAsNonString(value) ? "non-string" : "string")}");
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void The_generator_emits_every_value_so_that_ansible_reads_a_string(int index)
    {
        var entry = Fixture["values"]![index]!;
        var value = entry["value"]!.GetValue<string>();

        var (yaml, scalar) = EmitAsParam(value);

        // Read back as YAML: the exact value, whatever the form.
        Assert.Equal(value, scalar.Value);
        if (Result(entry) != "str")
        {
            // Ansible would misread it under !unsafe: double-quoted without a tag (every value of the fixture is template-free).
            Assert.True(Yaml11Resolution.IsTemplateFree(value), Describe(entry));
            Assert.True(scalar.Tag.IsEmpty, $"{Describe(entry)} keeps a tag: {yaml}");
            Assert.Equal(ScalarStyle.DoubleQuoted, scalar.Style);
            Assert.Contains("        x: \"", yaml, StringComparison.Ordinal);
            Assert.DoesNotContain("x: !unsafe", yaml, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal("!unsafe", scalar.Tag.Value);
            Assert.Contains("        x: !unsafe ", yaml, StringComparison.Ordinal);
        }
    }

    // --- the allow-list guard: a value with any other character never loses !unsafe, whatever the resolver says

    [Theory]
    [InlineData("{{ x }}")]
    [InlineData("{% if %}")]
    [InlineData("{# c #}")]
    [InlineData("{")]
    [InlineData("}")]
    [InlineData("%")]
    [InlineData("#")]
    [InlineData("0644 # c")]
    [InlineData("'")]
    [InlineData("\"")]
    [InlineData("\\")]
    [InlineData("$x")]
    [InlineData("/etc")]
    [InlineData("!x")]
    [InlineData("a|b")]
    [InlineData(">")]
    [InlineData("*a")]
    [InlineData("&a")]
    [InlineData("@a")]
    [InlineData("`a`")]
    [InlineData("a,b")]
    [InlineData("[a]")]
    [InlineData("a\rb")]
    [InlineData("a\u0085b")]
    [InlineData("a\x2028b")] // U+2028 LINE SEPARATOR
    [InlineData("é")]
    [InlineData("a\nb")]
    [InlineData("\nyes")]
    [InlineData("yes\n\n")]
    public void A_value_outside_the_allow_list_keeps_unsafe_even_if_it_would_resolve_as_another_type(string value)
    {
        Assert.False(Yaml11Resolution.IsTemplateFree(value));
        Assert.False(Yaml11Resolution.EmitsWithoutUnsafe(value, _ => true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("0644\n")]
    [InlineData("2024-01-31 10:00:00.5 +01:00")]
    [InlineData("a\tb ._:+~<=-Z9")]
    public void A_template_free_value_loses_unsafe_only_when_it_would_resolve_as_another_type(string value)
    {
        Assert.True(Yaml11Resolution.IsTemplateFree(value));
        Assert.True(Yaml11Resolution.EmitsWithoutUnsafe(value, _ => true));
        Assert.False(Yaml11Resolution.EmitsWithoutUnsafe(value, _ => false));
    }

    [Fact]
    public void Names_list_elements_and_dict_values_follow_the_same_rule()
    {
        var input = new PlaybookYamlInput(
            Guid.Parse("00000000-0000-0000-0000-0000000000d1"),
            1,
            "yes",
            ["web"],
            true,
            true,
            [new TaskYamlInput(1, "0644", Fqcn, new JsonObject
            {
                ["list"] = new JsonArray("on", "nginx"),
                ["dict"] = new JsonObject { ["k"] = "null", ["t"] = "{{ x }}" },
            }, [], null, null, null)]);

        var yaml = new YamlPlaybookGenerator().Generate(input).Yaml;

        Assert.Contains("- name: \"yes\"\n", yaml, StringComparison.Ordinal);
        Assert.Contains("    - name: \"0644\"\n", yaml, StringComparison.Ordinal);
        Assert.Contains("          - \"on\"\n          - !unsafe \"nginx\"\n", yaml, StringComparison.Ordinal);
        Assert.Contains("          k: \"null\"\n          t: !unsafe \"{{ x }}\"\n", yaml, StringComparison.Ordinal);
    }

    private static (string Yaml, YamlScalarNode Scalar) EmitAsParam(string value)
    {
        var input = new PlaybookYamlInput(
            Guid.Parse("00000000-0000-0000-0000-0000000000d1"),
            1,
            "Resolution",
            ["web"],
            true,
            true,
            [new TaskYamlInput(1, "Task", Fqcn, new JsonObject { ["x"] = value }, [], null, null, null)]);
        var yaml = new YamlPlaybookGenerator().Generate(input).Yaml;

        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        var play = (YamlMappingNode)((YamlSequenceNode)stream.Documents[0].RootNode).Children[0];
        var task = (YamlMappingNode)((YamlSequenceNode)play.Children[new YamlScalarNode("tasks")]).Children[0];
        var module = (YamlMappingNode)task.Children[new YamlScalarNode(Fqcn)];
        return (yaml, (YamlScalarNode)module.Children[new YamlScalarNode("x")]);
    }

    private static string Result(JsonNode entry) => entry["results"]!["double-quoted"]!.GetValue<string>();

    private static string Describe(JsonNode entry) => entry["value"]!.ToJsonString();
}
