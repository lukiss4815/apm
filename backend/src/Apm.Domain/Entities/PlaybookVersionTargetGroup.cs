namespace Apm.Domain.Entities;

/// <summary>Target host group of a version, ordered by <see cref="Position"/> (1-based).</summary>
public class PlaybookVersionTargetGroup
{
    private PlaybookVersionTargetGroup()
    {
    }

    public Guid VersionId { get; private set; }
    public Guid GroupId { get; private set; }
    public int Position { get; private set; }
}
