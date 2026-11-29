using System.Text.Json.Nodes;
using Apm.Application.Features.Modules.ImportModules;

namespace Apm.Application.Tests;

/// <summary>Pre-tooling checks of modules.json (ansible-integration.md §3.3 step 1).</summary>
public sealed class ModuleCatalogConfigValidatorTests
{
    private static ModuleConfigEntry Entry(string? fqcn, string[]? basic = null, string[]? denied = null, string? constraints = null) =>
        new(fqcn, basic ?? [], denied ?? [], constraints is null ? null : JsonNode.Parse(constraints)!.AsObject());

    private static string? Problem(ModuleCatalogConfig config)
    {
        ModuleCatalogConfigValidator.TryValidate(config, out _, out var problem);
        return problem;
    }

    [Fact]
    public void A_valid_configuration_collects_all_constraint_options()
    {
        var config = new ModuleCatalogConfig("2.22.0",
        [
            Entry("ansible.builtin.git", ["repo"], [], """
                {"mutuallyExclusive": [["separate_git_dir", "bare"]], "requiredBy": {"archive_prefix": ["archive"]},
                 "requiredIf": [{"option": "a", "value": true, "requires": ["b", "c"]}], "requiredOneOf": [["d"]], "requiredTogether": [["e", "f"]]}
                """),
            Entry("ansible.builtin.ping"),
        ]);

        Assert.True(ModuleCatalogConfigValidator.TryValidate(config, out var valid, out var problem), problem);
        Assert.Equal(["separate_git_dir", "bare", "archive", "archive_prefix", "b", "c", "a", "d", "e", "f"],
            valid!.Modules[0].ConstraintOptions);
        Assert.Equal("{}", valid.Modules[1].Constraints.ToJsonString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void AnsibleCore_must_be_set(string? ansibleCore)
        => Assert.Equal("'ansibleCore' is not set.", Problem(new ModuleCatalogConfig(ansibleCore, [Entry("a.b.c")])));

    [Fact]
    public void Modules_must_not_be_empty()
    {
        Assert.Equal("'modules' is empty.", Problem(new ModuleCatalogConfig("2.22.0", [])));
        Assert.Equal("'modules' is empty.", Problem(new ModuleCatalogConfig("2.22.0", null)));
    }

    [Fact]
    public void At_most_100_modules_are_accepted()
    {
        static ModuleCatalogConfig Config(int count) =>
            new("2.22.0", Enumerable.Range(0, count).Select(i => (ModuleConfigEntry?)Entry($"a.b.m{i}")).ToList());

        Assert.Null(Problem(Config(100)));
        Assert.Equal("'modules' has 101 entries; at most 100 are supported.", Problem(Config(101)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("copy")]
    [InlineData("Ansible.builtin.copy")]
    [InlineData("ansible.builtin.copy\n")]
    [InlineData("a.b.c.d")]
    public void Fqcn_must_match_the_schema_regex(string? fqcn)
        => Assert.Equal("Module entry 1 has an invalid FQCN.", Problem(new ModuleCatalogConfig("2.22.0", [Entry(fqcn)])));

    [Fact]
    public void Duplicate_fqcn_is_rejected()
        => Assert.Equal(
            "Module 'a.b.c' is listed more than once.",
            Problem(new ModuleCatalogConfig("2.22.0", [Entry("a.b.c"), Entry("a.b.c")])));

    [Fact]
    public void An_option_cannot_be_basic_and_denied()
        => Assert.Equal(
            "Module 'a.b.c': option 'x' is both basic and denied.",
            Problem(new ModuleCatalogConfig("2.22.0", [Entry("a.b.c", ["x"], ["x"])])));

    [Fact]
    public void Blank_option_names_are_rejected()
        => Assert.Equal(
            "Module 'a.b.c' has an invalid basicOptions or deniedOptions list.",
            Problem(new ModuleCatalogConfig("2.22.0", [Entry("a.b.c", [" "])])));

    [Theory]
    [InlineData("""{"mutuallyExclusive": [["a"]], "requiredWhen": []}""", "unknown constraint 'requiredWhen'.")]
    [InlineData("""{"mutuallyExclusive": ["a", "b"]}""", "constraint 'mutuallyExclusive' must contain non-empty lists of option names.")]
    [InlineData("""{"requiredOneOf": []}""", "constraint 'requiredOneOf' must be a non-empty list of option groups.")]
    [InlineData("""{"requiredIf": [{"option": "a", "requires": ["b"]}]}""", "each 'requiredIf' rule must have exactly 'option', 'value' and a non-empty 'requires' list.")]
    [InlineData("""{"requiredBy": {"a": []}}""", "constraint 'requiredBy' must map option names to non-empty lists of option names.")]
    public void Constraints_must_have_the_contract_shape(string constraints, string expected)
        => Assert.Equal(
            "Module 'a.b.c': " + expected,
            Problem(new ModuleCatalogConfig("2.22.0", [Entry("a.b.c", constraints: constraints)])));

    [Fact]
    public void The_committed_modules_json_is_valid()
    {
        // backend/config/modules.json = agent-docs/reference/modules.json (docker.md §2).
        var path = Path.Combine(FindBackendRoot(), "config", "modules.json");
        var config = System.Text.Json.JsonSerializer.Deserialize<ModuleCatalogConfig>(
            File.ReadAllText(path), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;

        Assert.True(ModuleCatalogConfigValidator.TryValidate(config, out var valid, out var problem), problem);
        Assert.Equal(21, valid!.Modules.Count);
        Assert.Equal("2.22.0", valid.AnsibleCore);
    }

    private static string FindBackendRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Apm.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("backend/ (Apm.slnx) not found above " + AppContext.BaseDirectory);
    }
}
