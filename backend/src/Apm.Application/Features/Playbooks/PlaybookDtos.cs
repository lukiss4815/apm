using System.Text.Json.Nodes;
using Apm.Domain;

namespace Apm.Application.Features.Playbooks;

/// <summary>Schema <c>UserRef</c>.</summary>
public sealed record UserRefDto(Guid Id, string DisplayName);

/// <summary>Schema <c>GroupRef</c>.</summary>
public sealed record GroupRefDto(Guid Id, string Name);

/// <summary>Schema <c>VersionRef</c>.</summary>
public sealed record VersionRefDto(Guid VersionId, int VersionNumber, string Status);

/// <summary>Schema <c>PlaybookSummary</c> (list item; no <c>allowedActions</c>, api.md §1).</summary>
public sealed record PlaybookSummaryDto(
    Guid Id,
    string Name,
    string? Description,
    UserRefDto Owner,
    IReadOnlyList<GroupRefDto> TargetGroups,
    VersionRefDto LatestVersion,
    VersionRefDto? LatestApprovedVersion,
    bool IsArchived,
    DateTimeOffset UpdatedAt);

/// <summary>Schema <c>Playbook</c> = <c>PlaybookSummary</c> + createdAt, draftVersionId, allowedActions (same property order).</summary>
public sealed record PlaybookDto(
    Guid Id,
    string Name,
    string? Description,
    UserRefDto Owner,
    IReadOnlyList<GroupRefDto> TargetGroups,
    VersionRefDto LatestVersion,
    VersionRefDto? LatestApprovedVersion,
    bool IsArchived,
    DateTimeOffset UpdatedAt,
    DateTimeOffset CreatedAt,
    Guid? DraftVersionId,
    IReadOnlyList<string> AllowedActions);

/// <summary>Schema <c>PlaybookPage</c>.</summary>
public sealed record PlaybookPageDto(IReadOnlyList<PlaybookSummaryDto> Items, int Page, int PageSize, int TotalCount);

/// <summary>Schema <c>VersionSummary</c>.</summary>
public sealed record VersionSummaryDto(
    Guid Id,
    int VersionNumber,
    string Status,
    UserRefDto CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? ReviewedAt);

/// <summary>Schema <c>TaskCondition</c>.</summary>
public sealed record TaskConditionDto(string Fact, string Operator, string Value);

/// <summary>Schema <c>PlaybookTask</c> of a response: <c>condition</c>, <c>become</c> and <c>changedWhen</c> are always present (api.md §1).</summary>
public sealed record PlaybookTaskDto(
    Guid Id,
    int Position,
    string Name,
    string ModuleFqcn,
    JsonObject Params,
    TaskConditionDto? Condition,
    bool? Become,
    bool? ChangedWhen);

/// <summary>Schema <c>Review</c>.</summary>
public sealed record ReviewDto(Guid Id, Guid VersionId, UserRefDto Reviewer, string Decision, string? Comment, DateTimeOffset CreatedAt);

/// <summary>Schema <c>ValidationState</c> (ansible-integration.md §6.5).</summary>
public sealed record ValidationStateDto(string Status, DateTimeOffset? CheckedAt);

/// <summary>Schema <c>PlaybookVersion</c>.</summary>
public sealed record PlaybookVersionDto(
    Guid Id,
    Guid PlaybookId,
    string PlaybookName,
    int VersionNumber,
    Guid? ParentVersionId,
    string Status,
    IReadOnlyList<GroupRefDto> TargetGroups,
    bool Become,
    bool GatherFacts,
    IReadOnlyList<PlaybookTaskDto> Tasks,
    UserRefDto CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? SubmittedAt,
    ReviewDto? Review,
    ValidationStateDto Validation,
    IReadOnlyList<string> AllowedActions,
    long RowVersion);

/// <summary>Schema <c>YamlPreview</c>.</summary>
public sealed record YamlPreviewDto(string Yaml, IReadOnlyDictionary<string, string[]> Errors);

/// <summary>Result of <c>downloadVersionYaml</c>: the UTF-8 bytes (no BOM), the file name and the SHA-256 of the bytes.</summary>
public sealed record VersionYamlFile(byte[] Content, string FileName, string Sha256);

/// <summary>Sort order of <c>listPlaybooks</c> (<c>sort</c> query values of the contract).</summary>
public enum PlaybookSort
{
    UpdatedAtDesc,
    UpdatedAtAsc,
    NameAsc,
    NameDesc,
}

/// <summary>Query of <c>listPlaybooks</c>; values already checked by model binding (api.md §3 step 2).</summary>
public sealed record PlaybookListQuery(
    string? Search,
    VersionStatus? Status,
    bool IncludeArchived,
    int Page,
    int PageSize,
    PlaybookSort Sort)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 100;

    /// <summary>The <c>sort</c> query values of the contract.</summary>
    public static IReadOnlyDictionary<string, PlaybookSort> SortValues { get; } = new Dictionary<string, PlaybookSort>(StringComparer.Ordinal)
    {
        ["updatedAt_desc"] = PlaybookSort.UpdatedAtDesc,
        ["updatedAt_asc"] = PlaybookSort.UpdatedAtAsc,
        ["name_asc"] = PlaybookSort.NameAsc,
        ["name_desc"] = PlaybookSort.NameDesc,
    };
}

/// <summary>Number, id and status of one version (for the summary of a playbook).</summary>
public sealed record VersionHead(Guid PlaybookId, Guid VersionId, int VersionNumber, VersionStatus Status);

/// <summary>Hash, result and time of the latest run of one tool (ansible-integration.md §6.5).</summary>
public sealed record LatestRun(bool Success, string YamlSha256, DateTimeOffset CreatedAt);

/// <summary>Schema <c>ValidationIssue</c>: 1-based <c>taskPosition</c> (null = the play), option name when known.</summary>
public sealed record ValidationIssueDto(int? TaskPosition, string? Field, string Rule, string Message, string Severity);

/// <summary>Schema <c>ValidationRun</c>.</summary>
public sealed record ValidationRunDto(
    Guid Id,
    string Tool,
    string? ToolVersion,
    bool Success,
    IReadOnlyList<ValidationIssueDto> Issues,
    string Output,
    string YamlSha256,
    int? DurationMs,
    DateTimeOffset CreatedAt);

/// <summary>Schema <c>ValidationResult</c>: the state after this request and the runs it stored (one or two).</summary>
public sealed record ValidationResultDto(ValidationStateDto State, IReadOnlyList<ValidationRunDto> Runs);
