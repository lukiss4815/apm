using System.ComponentModel.DataAnnotations;
using Apm.Api.Auth;
using Apm.Application.Features.Playbooks;
using Apm.Application.Features.Reviews;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Apm.Api.Controllers;

/// <summary>Decisions on submitted versions and the queue of a Reviewer (api.md §2). Self-review is rejected by the handler.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.RequireReviewer)]
[Route("api/v1")]
[Tags("Reviews")]
public sealed class ReviewsController : ControllerBase
{
    /// <summary>Approve or reject a version InReview; final. <c>Location</c> = the reviewed version (a review has no URL of its own).</summary>
    [HttpPost("versions/{versionId:guid}/reviews", Name = "createReview")]
    [ProducesResponseType<ReviewDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        Guid versionId,
        [FromBody] ReviewCreateRequest request,
        [FromServices] CreateReviewHandler handler,
        CancellationToken cancellationToken)
    {
        var review = await handler.HandleAsync(versionId, request.ToInput(), cancellationToken);
        return Created($"/api/v1/versions/{review.VersionId}", review);
    }

    /// <summary>Versions InReview, oldest first; the caller's own versions are left out.</summary>
    [HttpGet("reviews/pending", Name = "listPendingReviews")]
    [ProducesResponseType<IReadOnlyList<PendingReviewDto>>(StatusCodes.Status200OK)]
    public Task<IReadOnlyList<PendingReviewDto>> ListPending([FromServices] ListPendingReviewsHandler handler, CancellationToken cancellationToken)
        => handler.HandleAsync(cancellationToken);
}

/// <summary>
/// Schema <c>ReviewCreate</c>. Model binding checks only JSON types and that <c>decision</c> is present; its values and the
/// comment rules are checked by the handler, after the permission and state rules (api.md §3 step 6).
/// </summary>
public sealed class ReviewCreateRequest
{
    [Required(AllowEmptyStrings = true, ErrorMessage = "The decision is required.")]
    public string? Decision { get; set; }

    public string? Comment { get; set; }

    public ReviewInput ToInput() => new(Decision!, Comment);
}
