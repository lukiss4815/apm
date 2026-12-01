using System.Text.Json.Nodes;
using Apm.Application.Features.Modules.ImportModules;
using Apm.Application.Features.Playbooks;
using Apm.Application.Features.Playbooks.Validation;
using Apm.Application.Interfaces;
using Apm.Domain.Entities;

namespace Apm.Application.Tests.Playbooks;

/// <summary>
/// Module definitions as the import builds them: options from the recorded ansible-doc fixture (normalized, denied
/// options removed), settings from agent-docs/reference/modules.json; plus synthetic definitions for the rows no imported
/// option exercises (<c>dict</c>, <c>suboptions</c>, unsupported types, <c>requiredTogether</c>), ansible-integration.md §3.4.
/// </summary>
internal static class Level1TestData
{
    public static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    public static readonly Guid PlaybookId = Guid.Parse("00000000-0000-0000-0000-000000000b01");

    public static readonly HostGroup Web = HostGroup.Create("web", null, Guid.Empty, Now);
    public static readonly HostGroup Database = HostGroup.Create("database", null, Guid.Empty, Now);
    public static readonly HostGroup Legacy = Archived("legacy");

    public const string Synthetic = "test.synthetic.module";

    private static readonly Lazy<Dictionary<string, ModuleDefinition>> Catalog = new(BuildCatalog);

    public static IReadOnlyDictionary<string, ModuleDefinition> Modules => Catalog.Value;

    public static ModuleDefinition Module(string fqcn) => Catalog.Value[fqcn];

    public static IReadOnlyDictionary<Guid, HostGroup> Groups { get; } =
        new[] { Web, Database, Legacy }.ToDictionary(g => g.Id);

    public static Level1VersionContext Context(
        IReadOnlySet<Guid>? draftGroupIds = null,
        IReadOnlySet<Guid>? draftTaskIds = null,
        IReadOnlyDictionary<string, ModuleDefinition>? modules = null) =>
        new(PlaybookId, 3, "Install nginx", modules ?? Modules, Groups, draftGroupIds ?? new HashSet<Guid>(), draftTaskIds ?? new HashSet<Guid>());

    public static VersionContentInput Content(params TaskInput[] tasks) => new([Web.Id], false, true, tasks);

    public static TaskInput Task(int position, string fqcn, JsonObject parameters, string name = "A task") =>
        new(null, position, name, fqcn, parameters, null, null, null);

    public static TaskInput Copy(int position = 1) =>
        Task(position, "ansible.builtin.copy", new JsonObject { ["content"] = "x", ["dest"] = "/tmp/x", ["mode"] = "0644" });

    public static HostGroup Archived(string name)
    {
        var group = HostGroup.Create(name, null, Guid.Empty, Now);
        group.Archive(Now);
        return group;
    }

    private static Dictionary<string, ModuleDefinition> BuildCatalog()
    {
        var docs = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ansible-doc-2.22.0.docs.json")))!.AsObject();
        var config = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "agent-docs", "reference", "modules.json")))!["modules"]!.AsArray();

        var catalog = new Dictionary<string, ModuleDefinition>(StringComparer.Ordinal);
        foreach (var entry in config)
        {
            var fqcn = entry!["fqcn"]!.GetValue<string>();
            var denied = Strings(entry["deniedOptions"]);
            var doc = docs[fqcn]!.AsObject();
            catalog[fqcn] = ModuleDefinition.Import(
                fqcn,
                new ModuleImportData(
                    ModuleDocNormalizer.ShortDescription(doc),
                    ModuleDocNormalizer.Options(doc, denied),
                    (JsonObject?)entry["constraints"]?.DeepClone() ?? [],
                    Strings(entry["basicOptions"]),
                    denied,
                    "2.22.0"),
                Now);
        }

        catalog[Synthetic] = SyntheticModule();

        var disabled = ModuleDefinition.Import("test.synthetic.disabled", Data(new JsonObject { ["x"] = Option("str") }, [], []), Now);
        disabled.SetEnabled(false);
        catalog[disabled.Fqcn] = disabled;
        return catalog;
    }

    /// <summary>
    /// <c>env</c> (dict), <c>items</c> (list of dicts with suboptions), <c>nested</c> (suboptions), <c>blob</c>
    /// (unsupported type), <c>tags</c> (list without elements), <c>left</c>/<c>right</c> (requiredTogether); denied:
    /// <c>password</c>, <c>secret</c>.
    /// </summary>
    private static ModuleDefinition SyntheticModule()
    {
        var suboptions = new JsonObject { ["a"] = Option("int"), ["password"] = Option("str") };
        var options = new JsonObject
        {
            ["env"] = Option("dict"),
            ["items"] = new JsonObject { ["type"] = "list", ["elements"] = "dict", ["suboptions"] = suboptions.DeepClone() },
            ["nested"] = new JsonObject { ["type"] = "dict", ["suboptions"] = suboptions.DeepClone() },
            ["blob"] = Option("jsonarg"),
            ["tags"] = Option("list"),
            ["matrix"] = new JsonObject { ["type"] = "list", ["elements"] = "list" },
            ["left"] = Option("str"),
            ["right"] = Option("str"),
            ["plain"] = Option("str"),
        };
        var constraints = new JsonObject { ["requiredTogether"] = new JsonArray(new JsonArray("left", "right")) };
        return ModuleDefinition.Import(Synthetic, Data(options, ["password", "secret"], ["plain", "env"], constraints), Now);
    }

    private static ModuleImportData Data(JsonObject options, string[] denied, string[] basic, JsonObject? constraints = null) =>
        new("Synthetic module", options, constraints ?? [], basic, denied, "2.22.0");

    private static JsonObject Option(string type) => new() { ["type"] = type };

    private static List<string> Strings(JsonNode? node) => node?.AsArray().Select(n => n!.GetValue<string>()).ToList() ?? [];

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (directory with AGENTS.md) not found above " + AppContext.BaseDirectory);
    }
}

/// <summary>Records the input and returns YAML of a configurable size; the real generator is tested in Apm.Infrastructure.Tests.</summary>
internal sealed class RecordingGenerator(int yamlBytes = 10) : IPlaybookYamlGenerator
{
    public PlaybookYamlInput? Input { get; private set; }

    public GeneratedPlaybook Generate(PlaybookYamlInput input)
    {
        Input = input;
        return new GeneratedPlaybook(new string('x', yamlBytes), new string('0', 64), []);
    }
}
