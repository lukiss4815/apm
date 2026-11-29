using System.Text.Json.Nodes;
using Apm.Application.Features.Modules.ImportModules;

namespace Apm.Application.Tests;

/// <summary>Normalization of ansible-doc metadata (ansible-integration.md §3.4).</summary>
public sealed class ModuleDocNormalizerTests
{
    private static readonly string[] Whitelist =
        ["type", "elements", "required", "default", "choices", "choiceDescriptions", "aliases", "description", "suboptions"];

    private static readonly Lazy<JsonObject> Fixture = new(() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ansible-doc-2.22.0.docs.json")))!.AsObject());

    private static JsonObject Doc(string fqcn) => Fixture.Value[fqcn]!.AsObject();

    [Fact]
    public void Fixture_options_keep_only_whitelisted_keys_and_always_have_a_type()
    {
        foreach (var (fqcn, doc) in Fixture.Value)
        {
            var options = ModuleDocNormalizer.Options(doc!.AsObject(), []);
            Assert.NotEmpty(options);
            foreach (var (name, option) in options)
            {
                var keys = option!.AsObject().Select(k => k.Key).ToList();
                Assert.All(keys, k => Assert.Contains(k, Whitelist));
                Assert.True(option["type"] is JsonValue, $"{fqcn}.{name} has no type");
                Assert.True(option["description"] is JsonArray, $"{fqcn}.{name} description is not a list");
            }
        }
    }

    [Fact]
    public void Missing_type_becomes_str()
    {
        var options = ModuleDocNormalizer.Options(Doc("ansible.builtin.package"), []);

        Assert.Equal("str", options["name"]!["type"]!.GetValue<string>());
        Assert.Equal("str", options["state"]!["type"]!.GetValue<string>());
        Assert.Equal("str", options["use"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Map_choices_become_a_list_plus_choice_descriptions_in_order()
    {
        var source = Doc("ansible.builtin.file")["options"]!["state"]!["choices"]!.AsObject();
        var state = ModuleDocNormalizer.Options(Doc("ansible.builtin.file"), [])["state"]!;

        Assert.Equal(source.Select(c => c.Key), state["choices"]!.AsArray().Select(c => c!.GetValue<string>()));
        var descriptions = state["choiceDescriptions"]!.AsObject();
        Assert.Equal(source.Select(c => c.Key), descriptions.Select(d => d.Key));
        Assert.Equal(source["absent"]!.GetValue<string>(), descriptions["absent"]!.GetValue<string>());
    }

    [Fact]
    public void List_choices_stay_unchanged_without_choice_descriptions()
    {
        var source = Doc("ansible.builtin.apt")["options"]!["state"]!["choices"]!;
        var state = ModuleDocNormalizer.Options(Doc("ansible.builtin.apt"), [])["state"]!;

        Assert.True(JsonNode.DeepEquals(source, state["choices"]));
        Assert.Null(state["choiceDescriptions"]);
    }

    [Fact]
    public void An_explicit_null_default_stays_present()
    {
        var policy = ModuleDocNormalizer.Options(Doc("ansible.builtin.apt"), [])["policy_rc_d"]!.AsObject();

        Assert.True(policy.TryGetPropertyValue("default", out var value));
        Assert.Null(value);
    }

    [Fact]
    public void An_option_without_default_has_no_default_key()
    {
        var dest = ModuleDocNormalizer.Options(Doc("ansible.builtin.copy"), [])["dest"]!.AsObject();

        Assert.False(dest.ContainsKey("default"));
        Assert.True(dest["required"]!.GetValue<bool>());
    }

    [Fact]
    public void Denied_options_are_removed()
    {
        var command = ModuleDocNormalizer.Options(Doc("ansible.builtin.command"), ["free_form"]);
        var getUrl = ModuleDocNormalizer.Options(Doc("ansible.builtin.get_url"), ["url_password", "headers"]);

        Assert.False(command.ContainsKey("free_form"));
        Assert.True(command.ContainsKey("cmd"));
        Assert.False(getUrl.ContainsKey("url_password"));
        Assert.False(getUrl.ContainsKey("headers"));
        Assert.True(getUrl.ContainsKey("url"));
    }

    [Fact]
    public void Synthetic_shapes_string_description_unknown_keys_and_recursive_suboptions()
    {
        var doc = JsonNode.Parse("""
            {
              "short_description": "Test",
              "description": ["ignored"],
              "options": {
                "a": { "description": "single string", "version_added": "2.0", "future_key": 1, "aliases": ["b"] },
                "c": { "type": "list", "elements": "str", "description": ["p1", "p2"],
                       "suboptions": { "d": { "description": "sub", "choices": { "x": "X", "y": ["Y1", "Y2"] }, "unknown": true } } }
              }
            }
            """)!.AsObject();

        var options = ModuleDocNormalizer.Options(doc, []);

        Assert.Equal("""{"type":"str","aliases":["b"],"description":["single string"]}""", options["a"]!.ToJsonString());
        var d = options["c"]!["suboptions"]!["d"]!;
        Assert.Equal("""{"type":"str","choices":["x","y"],"choiceDescriptions":{"x":"X","y":"Y1 Y2"},"description":["sub"]}""", d.ToJsonString());
        Assert.Equal("Test", ModuleDocNormalizer.ShortDescription(doc));
        Assert.Equal(["a", "c"], ModuleDocNormalizer.OptionNames(doc));
    }

    [Fact]
    public void An_option_that_is_not_an_object_is_a_format_error()
    {
        var doc = JsonNode.Parse("""{"short_description": "x", "options": {"a": "text"}}""")!.AsObject();

        Assert.Throws<ModuleDocFormatException>(() => ModuleDocNormalizer.Options(doc, []));
    }

    [Fact]
    public void Markup_in_short_description_is_passed_through()
    {
        Assert.Equal("Manages packages with the I(dnf) package manager", ModuleDocNormalizer.ShortDescription(Doc("ansible.builtin.dnf")));
    }
}
