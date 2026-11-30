using System.Text.Json.Nodes;
using Apm.Application.Interfaces;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks.Validation;

/// <summary>The operation level 1 runs for; it decides the group count, the task id rule and the submit-only rule (§4.3).</summary>
public enum Level1Operation
{
    CreatePlaybook,
    UpdatePlaybook,
    Save,
    Preview,
    Validate,
    Submit,
}

/// <summary>
/// What level 1 needs besides the content of a version operation. <see cref="Modules"/> and <see cref="Groups"/> hold
/// the definitions the content refers to (a missing entry = unknown); <see cref="DraftGroupIds"/> and
/// <see cref="DraftTaskIds"/> are the ids currently stored in the Draft. The playbook values go into the generated YAML.
/// </summary>
public sealed record Level1VersionContext(
    Guid PlaybookId,
    int VersionNumber,
    string PlaybookName,
    IReadOnlyDictionary<string, ModuleDefinition> Modules,
    IReadOnlyDictionary<Guid, HostGroup> Groups,
    IReadOnlySet<Guid> DraftGroupIds,
    IReadOnlySet<Guid> DraftTaskIds);

/// <summary>Result of <see cref="Level1Validator.ValidatePlaybook"/>.</summary>
public sealed record Level1PlaybookResult(IReadOnlyDictionary<string, string[]> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Result of <see cref="Level1Validator.ValidateVersion"/>:
/// <see cref="Errors"/> keyed as in api.md §6; <see cref="NormalizedParams"/> per task in request order (what a save
/// stores, §4.2); <see cref="Elements"/> = the content without every element that has an error (§5.2 <i>Preview</i>);
/// <see cref="Generated"/> = the YAML of <see cref="Elements"/> (the preview text; equals the full content when valid).
/// </summary>
public sealed record Level1VersionResult(
    IReadOnlyDictionary<string, string[]> Errors,
    IReadOnlyList<JsonObject> NormalizedParams,
    PlaybookYamlInput Elements,
    GeneratedPlaybook Generated)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Collects error messages per key (ordinal keys, insertion order, identical messages once).</summary>
public sealed class Level1Errors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public int Count => _errors.Count;

    public bool Has(string key) => _errors.ContainsKey(key);

    public void Add(string key, string message)
    {
        if (!_errors.TryGetValue(key, out var messages))
        {
            _errors[key] = messages = [];
        }

        if (!messages.Contains(message, StringComparer.Ordinal))
        {
            messages.Add(message);
        }
    }

    public IReadOnlyDictionary<string, string[]> ToDictionary() =>
        _errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal);
}
