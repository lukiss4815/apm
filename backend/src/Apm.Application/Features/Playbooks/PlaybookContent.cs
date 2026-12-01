using System.Text.Json.Nodes;

namespace Apm.Application.Features.Playbooks;

/// <summary>
/// Body of <c>createPlaybook</c> (<see cref="TargetGroupIds"/> set) and <c>updatePlaybook</c> (<c>null</c>). Model binding
/// checks only JSON syntax, types and required properties (api.md §3 step 2); every limit is level 1.
/// </summary>
public sealed record PlaybookFieldsInput(string Name, string? Description, IReadOnlyList<Guid>? TargetGroupIds);

/// <summary>Content of a version: the body of save (<c>VersionUpdate</c> without <c>rowVersion</c>) and preview, or the stored Draft for validate and submit.</summary>
public sealed record VersionContentInput(
    IReadOnlyList<Guid> TargetGroupIds,
    bool Become,
    bool GatherFacts,
    IReadOnlyList<TaskInput> Tasks);

/// <summary>Schema <c>PlaybookTask</c> of a request. <see cref="Id"/> is absent for a new task.</summary>
public sealed record TaskInput(
    Guid? Id,
    int Position,
    string Name,
    string ModuleFqcn,
    JsonObject Params,
    TaskConditionInput? Condition,
    bool? Become,
    bool? ChangedWhen);

/// <summary>Schema <c>TaskCondition</c>; every part is allow-listed by level 1.</summary>
public sealed record TaskConditionInput(string Fact, string Operator, string Value);
