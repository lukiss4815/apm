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

    internal static PlaybookVersionTargetGroup Create(Guid versionId, Guid groupId, int position) =>
        new() { VersionId = versionId, GroupId = groupId, Position = position };

    /// <summary>A kept group keeps its row; only the position changes (database.md §6, <c>pvtg_group_active</c> fires on INSERT).</summary>
    internal void MoveTo(int position) => Position = position;
}
