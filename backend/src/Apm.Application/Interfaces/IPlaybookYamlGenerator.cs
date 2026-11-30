using System.Text.Json.Nodes;

namespace Apm.Application.Interfaces;

/// <summary>
/// Deterministic playbook YAML generator (ansible-integration.md §5). One generator produces the preview, the validated
/// text, the frozen submitted text and the download. Generation from stored data never throws (§5 introduction).
/// </summary>
public interface IPlaybookYamlGenerator
{
    GeneratedPlaybook Generate(PlaybookYamlInput input);
}

/// <summary>
/// Generator input. <see cref="PlaybookId"/> and <see cref="VersionNumber"/> go into the header comment only;
/// <see cref="PlaybookName"/> is the play <c>name</c>; <see cref="TargetGroups"/> are group names in position order.
/// </summary>
public sealed record PlaybookYamlInput(
    Guid PlaybookId,
    int VersionNumber,
    string PlaybookName,
    IReadOnlyList<string> TargetGroups,
    bool Become,
    bool GatherFacts,
    IReadOnlyList<TaskYamlInput> Tasks);

/// <summary>
/// One task in emission order. <see cref="BasicOptions"/> of its module decide the params order (§5.2).
/// <see cref="Name"/> is <c>null</c> only when a preview omits an invalid name. <see cref="Position"/> is copied to
/// <see cref="TaskLines.Position"/>.
/// </summary>
public sealed record TaskYamlInput(
    int Position,
    string? Name,
    string ModuleFqcn,
    JsonObject Params,
    IReadOnlyList<string> BasicOptions,
    TaskYamlCondition? Condition,
    bool? Become,
    bool? ChangedWhen);

/// <summary>Structured condition (§5.4): <c>ansible_facts['&lt;fact&gt;'] &lt;operator&gt; '&lt;value&gt;'</c>.</summary>
public sealed record TaskYamlCondition(string Fact, string Operator, string Value);

/// <summary>Generator output: the YAML, the lowercase hex SHA-256 of its UTF-8 bytes and the line map (§5.6).</summary>
public sealed record GeneratedPlaybook(string Yaml, string Sha256, IReadOnlyList<TaskLines> Tasks);

/// <summary>
/// Lines (1-based) of one task item of <c>tasks</c>: <see cref="StartLine"/> = its first line (<c>- name:</c>),
/// <see cref="EndLine"/> = its last content line, <see cref="ParamLines"/> = option name → line of its key.
/// </summary>
public sealed record TaskLines(int Position, int StartLine, int EndLine, IReadOnlyDictionary<string, int> ParamLines);
