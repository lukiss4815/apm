namespace Apm.Domain.Entities;

/// <summary>The single, final decision on a submitted version. Inserting it sets the version status (database trigger).</summary>
public class Review
{
    private Review()
    {
    }

    public Guid Id { get; private set; }
    public Guid VersionId { get; private set; }
    public Guid ReviewerId { get; private set; }
    public ReviewDecision Decision { get; private set; }
    public string? Comment { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// The decision of <paramref name="reviewerId"/> on a version. Who may review, the status of the version and the comment
    /// rules are checked by the use case; the database trigger checks them again and sets the version status.
    /// </summary>
    public static Review Create(Guid versionId, Guid reviewerId, ReviewDecision decision, string? comment, DateTimeOffset createdAt) =>
        new()
        {
            Id = Guid.CreateVersion7(createdAt),
            VersionId = versionId,
            ReviewerId = reviewerId,
            Decision = decision,
            Comment = comment,
            CreatedAt = createdAt,
        };
}
