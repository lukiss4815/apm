using Apm.Application.Features.Playbooks;

namespace Apm.Application.Features.Reviews;

/// <summary>Schema <c>PendingReview</c> (list item; no <c>allowedActions</c>, api.md §1).</summary>
public sealed record PendingReviewDto(
    Guid VersionId,
    Guid PlaybookId,
    string PlaybookName,
    int VersionNumber,
    IReadOnlyList<GroupRefDto> TargetGroups,
    UserRefDto Author,
    DateTimeOffset SubmittedAt);

/// <summary>Schema <c>ReviewCreate</c> as sent: only JSON types and the presence of <c>decision</c> are checked so far.</summary>
public sealed record ReviewInput(string Decision, string? Comment);
