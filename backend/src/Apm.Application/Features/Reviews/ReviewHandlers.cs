using System.Text.Json.Nodes;
using Apm.Application.Common;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Playbooks;
using Apm.Application.Features.Playbooks.Validation;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Reviews;

/// <summary>
/// <c>createReview</c> (a Reviewer who is not the version author – also an Admin). Order of checks (api.md §4): 404 → 403
/// <c>self_review_forbidden</c> → 409 (<c>playbook_archived</c> &gt; <c>version_not_in_review</c>) → 400 on the content.
/// Locks the playbook row like every other operation that checks its state, so reviews and an archive run one after the other.
/// Only the review is inserted: the database trigger sets the version status, so the version is read untracked and re-read
/// after the save (database.md §6).
/// </summary>
public sealed class CreateReviewHandler(
    IPlaybookRepository playbooks,
    IPlaybookVersionRepository versions,
    IReviewRepository reviews,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    private static readonly TriggerCase[] Triggers = [PlaybookTriggerCases.ReviewOfVersionNotInReview];

    public async Task<ReviewDto> HandleAsync(Guid versionId, ReviewInput input, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var playbook = await playbooks.FindForUpdateByVersionAsync(versionId, cancellationToken) ?? throw PlaybookErrors.VersionNotFound();
        var version = await versions.GetAsync(versionId, withContent: false, tracked: false, cancellationToken)
                      ?? throw PlaybookErrors.VersionNotFound();
        EnsureMayReview(version, playbook);

        var (decision, comment) = ReviewRules.Validate(input);

        // In the precision PostgreSQL stores, so the response equals a later read.
        var now = ValidateVersionHandler.TruncateToMicroseconds(timeProvider.GetUtcNow());
        var review = Review.Create(version.Id, currentUser.Id, decision, comment, now);
        reviews.Add(review);
        playbook.Touch(now);
        auditLog.Add(PlaybookAudit.Version(
            decision == ReviewDecision.Approved ? AuditActions.VersionApproved : AuditActions.VersionRejected,
            version,
            currentUser.Id,
            now,
            new JsonObject { ["reviewId"] = review.Id.ToString() }));

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            var stored = await StoredReviewAsync(version.Id, decision, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return stored;
        }
        catch (DatabaseTriggerException ex) when (TriggerConflicts.Map(ex, Triggers) is { } conflict)
        {
            throw conflict;
        }
    }

    private void EnsureMayReview(PlaybookVersion version, Playbook playbook)
    {
        // The endpoint's policy already requires the role; checked again because business rules live here.
        if (!currentUser.HasRole(AppRoles.Reviewer))
        {
            throw PlaybookErrors.Forbidden("Only a Reviewer can approve or reject a version.");
        }

        if (!VersionPermissions.CanReview(currentUser, version))
        {
            throw PlaybookErrors.SelfReviewForbidden();
        }

        if (playbook.IsArchived)
        {
            throw PlaybookErrors.PlaybookArchived();
        }

        if (version.Status != VersionStatus.InReview)
        {
            throw PlaybookErrors.VersionNotInReview();
        }
    }

    /// <summary>The review as stored; the version must carry the status the trigger derives from the decision.</summary>
    private async Task<ReviewDto> StoredReviewAsync(Guid versionId, ReviewDecision decision, CancellationToken cancellationToken)
    {
        var expected = decision == ReviewDecision.Approved ? VersionStatus.Approved : VersionStatus.Rejected;
        var version = await versions.GetAsync(versionId, withContent: false, tracked: false, cancellationToken);
        var review = await versions.GetReviewAsync(versionId, cancellationToken);
        return review is not null && version?.Status == expected
            ? review
            : throw new InvalidOperationException($"The review of version {versionId} did not set the status {expected}.");
    }
}

/// <summary>Content rules of a review (api.md §4), checked after the permission and state rules.</summary>
public static class ReviewRules
{
    /// <summary>The decision and the comment to store; throws 400 with every error (keys <c>decision</c>, <c>comment</c>).</summary>
    public static (ReviewDecision Decision, string? Comment) Validate(ReviewInput input)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        // Exact names only: Enum.TryParse would also accept numbers ("0") and lists ("Approved,Rejected").
        ReviewDecision? decision = input.Decision switch
        {
            nameof(ReviewDecision.Approved) => ReviewDecision.Approved,
            nameof(ReviewDecision.Rejected) => ReviewDecision.Rejected,
            _ => null,
        };
        if (decision is null)
        {
            errors["decision"] = ["The decision must be one of: Approved, Rejected."];
        }

        var blank = string.IsNullOrWhiteSpace(input.Comment);
        if (TextRules.CheckComment(input.Comment) is { } commentError)
        {
            errors["comment"] = [commentError];
        }
        else if (blank && decision == ReviewDecision.Rejected)
        {
            errors["comment"] = ["A comment is required to reject a version."];
        }

        return errors.Count == 0
            ? (decision!.Value, blank ? null : input.Comment)
            : throw new RequestValidationException(errors);
    }
}

/// <summary><c>listPendingReviews</c> (Reviewer): versions InReview, oldest first, without the caller's own (api.md §7).</summary>
public sealed class ListPendingReviewsHandler(IReviewRepository reviews, IPlaybookVersionRepository versions, ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<PendingReviewDto>> HandleAsync(CancellationToken cancellationToken)
    {
        if (!currentUser.HasRole(AppRoles.Reviewer))
        {
            throw PlaybookErrors.Forbidden("Only a Reviewer can list pending reviews.");
        }

        var pending = await reviews.ListPendingAsync(currentUser.Id, cancellationToken);
        if (pending.Count == 0)
        {
            return pending;
        }

        var groups = await versions.GetTargetGroupsAsync(pending.Select(p => p.VersionId).ToList(), cancellationToken);
        return pending.Select(p => p with { TargetGroups = groups.GetValueOrDefault(p.VersionId, []) }).ToList();
    }
}
