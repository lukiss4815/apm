namespace Apm.Domain.Entities;

/// <summary>Numbered version of a playbook. Draft → InReview → Approved | Rejected; immutable once submitted.</summary>
public class PlaybookVersion
{
    private readonly List<PlaybookTask> _tasks = [];
    private readonly List<PlaybookVersionTargetGroup> _targetGroups = [];

    private PlaybookVersion()
    {
    }

    public Guid Id { get; private set; }
    public Guid PlaybookId { get; private set; }
    public int VersionNumber { get; private set; }
    public Guid? ParentVersionId { get; private set; }
    public VersionStatus Status { get; private set; }
    public bool Become { get; private set; }
    public bool GatherFacts { get; private set; }

    /// <summary>Frozen on submit; <c>null</c> for a Draft.</summary>
    public string? GeneratedYaml { get; private set; }

    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>, the optimistic concurrency token (API <c>rowVersion</c>).</summary>
    public uint RowVersion { get; private set; }

    public IReadOnlyCollection<PlaybookTask> Tasks => _tasks;
    public IReadOnlyCollection<PlaybookVersionTargetGroup> TargetGroups => _targetGroups;
}
