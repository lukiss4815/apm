using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using Apm.Application.Features.Playbooks;

namespace Apm.Api.Controllers;

// Request bodies of the playbook and version operations. Model binding checks only JSON syntax, JSON types and required
// properties (api.md §3 step 2): every length, pattern, enum and range limit of the schemas is level 1, so no such
// attributes here, and required strings accept "" (level 1 reports an empty name with its own key).

/// <summary>Schema <c>PlaybookCreate</c>.</summary>
public sealed class PlaybookCreateRequest
{
    [Required(AllowEmptyStrings = true, ErrorMessage = "The name is required.")]
    public string? Name { get; set; }

    public string? Description { get; set; }

    [Required(ErrorMessage = "The target groups are required.")]
    public List<Guid>? TargetGroupIds { get; set; }

    public PlaybookFieldsInput ToInput() => new(Name!, Description, TargetGroupIds!);
}

/// <summary>Schema <c>PlaybookUpdate</c>.</summary>
public sealed class PlaybookUpdateRequest
{
    [Required(AllowEmptyStrings = true, ErrorMessage = "The name is required.")]
    public string? Name { get; set; }

    public string? Description { get; set; }

    public PlaybookFieldsInput ToInput() => new(Name!, Description, null);
}

/// <summary>Schema <c>PreviewRequest</c> (and the content part of <c>VersionUpdate</c>).</summary>
public class VersionContentRequest
{
    [Required(ErrorMessage = "The target groups are required.")]
    public List<Guid>? TargetGroupIds { get; set; }

    [Required(ErrorMessage = "become is required.")]
    public bool? Become { get; set; }

    [Required(ErrorMessage = "gatherFacts is required.")]
    public bool? GatherFacts { get; set; }

    [Required(ErrorMessage = "The tasks are required.")]
    public List<PlaybookTaskRequest?>? Tasks { get; set; }

    public VersionContentInput ToInput() => new(
        TargetGroupIds!,
        Become!.Value,
        GatherFacts!.Value,
        Tasks!.Select(t => t?.ToInput()!).ToList());
}

/// <summary>Schema <c>VersionUpdate</c>.</summary>
public sealed class VersionUpdateRequest : VersionContentRequest
{
    [Required(ErrorMessage = "rowVersion is required.")]
    public long? RowVersion { get; set; }
}

/// <summary>Schema <c>PlaybookTask</c> of a request.</summary>
public sealed class PlaybookTaskRequest
{
    public Guid? Id { get; set; }

    [Required(ErrorMessage = "The position is required.")]
    public int? Position { get; set; }

    [Required(AllowEmptyStrings = true, ErrorMessage = "The name is required.")]
    public string? Name { get; set; }

    [Required(AllowEmptyStrings = true, ErrorMessage = "The module is required.")]
    public string? ModuleFqcn { get; set; }

    [Required(ErrorMessage = "The params are required.")]
    public JsonObject? Params { get; set; }

    public TaskConditionRequest? Condition { get; set; }

    public bool? Become { get; set; }

    public bool? ChangedWhen { get; set; }

    public TaskInput ToInput() => new(
        Id,
        Position!.Value,
        Name!,
        ModuleFqcn!,
        Params!,
        Condition is null ? null : new TaskConditionInput(Condition.Fact!, Condition.Operator!, Condition.Value!),
        Become,
        ChangedWhen);
}

/// <summary>Schema <c>TaskCondition</c>; the allow-lists are level 1.</summary>
public sealed class TaskConditionRequest
{
    [Required(AllowEmptyStrings = true, ErrorMessage = "The fact is required.")]
    public string? Fact { get; set; }

    [Required(AllowEmptyStrings = true, ErrorMessage = "The operator is required.")]
    public string? Operator { get; set; }

    [Required(AllowEmptyStrings = true, ErrorMessage = "The value is required.")]
    public string? Value { get; set; }
}
