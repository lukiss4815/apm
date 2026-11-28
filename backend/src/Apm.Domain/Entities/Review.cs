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
}
