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

    public bool IsDraft => Status == VersionStatus.Draft;

    /// <summary>Tasks in position order.</summary>
    public IReadOnlyList<PlaybookTask> OrderedTasks => _tasks.OrderBy(t => t.Position).ToList();

    /// <summary>Target group ids in position order.</summary>
    public IReadOnlyList<Guid> OrderedGroupIds => _targetGroups.OrderBy(g => g.Position).Select(g => g.GroupId).ToList();

    /// <summary>Version 1 of a new playbook: a Draft with <c>become = false</c>, <c>gather_facts = true</c> and no tasks (api.md §4).</summary>
    public static PlaybookVersion CreateFirst(Guid playbookId, Guid createdBy, IReadOnlyList<Guid> groupIds, DateTimeOffset now)
    {
        var version = NewDraft(playbookId, 1, parentVersionId: null, createdBy, now);
        version.Become = false;
        version.GatherFacts = true;
        version.AddGroups(groupIds);
        return version;
    }

    /// <summary>
    /// A new Draft copied from <paramref name="source"/> (any status, workflow.md §2): settings, tasks (new ids) and the
    /// target groups for which <paramref name="isGroupActive"/> holds, in their order, renumbered <c>1..n</c>.
    /// </summary>
    public static PlaybookVersion CreateDraftFrom(
        PlaybookVersion source,
        int versionNumber,
        Guid createdBy,
        Func<Guid, bool> isGroupActive,
        DateTimeOffset now)
    {
        if (versionNumber <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(versionNumber), versionNumber, "Version numbers are positive.");
        }

        var version = NewDraft(source.PlaybookId, versionNumber, source.Id, createdBy, now);
        version.Become = source.Become;
        version.GatherFacts = source.GatherFacts;
        version.AddGroups(source.OrderedGroupIds.Where(isGroupActive).ToList());
        foreach (var task in source.OrderedTasks)
        {
            version._tasks.Add(task.CopyTo(version.Id, now));
        }

        return version;
    }

    /// <summary>
    /// Save of a Draft (api.md §4): settings, target groups and tasks are replaced. Tasks with an id are kept and updated,
    /// tasks without one are new, the others are removed; positions = list index + 1. Groups are replaced as a diff – a
    /// kept group keeps its row (only the position changes), so <c>pvtg_group_active</c> does not fire for it.
    /// Returns the new child rows; the caller must track them explicitly (a new entity with a set key found only through a
    /// navigation would otherwise be treated as existing).
    /// </summary>
    public VersionContentChanges ReplaceContent(
        bool become,
        bool gatherFacts,
        IReadOnlyList<Guid> groupIds,
        IReadOnlyList<TaskContent> tasks,
        DateTimeOffset now)
    {
        EnsureDraft();
        if (groupIds.Distinct().Count() != groupIds.Count)
        {
            throw new ArgumentException("Target groups must be distinct.", nameof(groupIds));
        }

        Become = become;
        GatherFacts = gatherFacts;

        // Groups: diff by group id.
        var existingGroups = _targetGroups.ToDictionary(g => g.GroupId);
        var addedGroups = new List<PlaybookVersionTargetGroup>();
        _targetGroups.RemoveAll(g => !groupIds.Contains(g.GroupId));
        for (var i = 0; i < groupIds.Count; i++)
        {
            if (existingGroups.TryGetValue(groupIds[i], out var kept))
            {
                kept.MoveTo(i + 1);
            }
            else
            {
                var group = PlaybookVersionTargetGroup.Create(Id, groupIds[i], i + 1);
                _targetGroups.Add(group);
                addedGroups.Add(group);
            }
        }

        // Tasks: keep by id, add new, remove the rest.
        var existingTasks = _tasks.ToDictionary(t => t.Id);
        var keptIds = tasks.Where(t => t.Id is not null).Select(t => t.Id!.Value).ToHashSet();
        if (keptIds.Count != tasks.Count(t => t.Id is not null) || !keptIds.IsSubsetOf(existingTasks.Keys))
        {
            throw new ArgumentException("A task id is repeated or does not belong to this Draft.", nameof(tasks));
        }

        var addedTasks = new List<PlaybookTask>();
        _tasks.RemoveAll(t => !keptIds.Contains(t.Id));
        for (var i = 0; i < tasks.Count; i++)
        {
            var content = tasks[i];
            if (content.Id is { } id)
            {
                existingTasks[id].Update(i + 1, content);
            }
            else
            {
                var task = PlaybookTask.Create(Id, i + 1, content, now);
                _tasks.Add(task);
                addedTasks.Add(task);
            }
        }

        UpdatedAt = now;
        return new VersionContentChanges(addedTasks, addedGroups);
    }

    /// <summary>
    /// Submit (workflow.md §2): Draft → InReview with the frozen YAML and the submission time, set together
    /// (<c>playbook_versions_submitted_consistent</c>). A plain update of the Draft row (database.md §6): <c>updated_at</c>
    /// is not changed. The caller has checked level 1, the target groups and the validation state.
    /// </summary>
    public void Submit(string generatedYaml, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(generatedYaml);
        EnsureDraft();
        Status = VersionStatus.InReview;
        GeneratedYaml = generatedYaml;
        SubmittedAt = now;
    }

    public void EnsureDraft()
    {
        if (!IsDraft)
        {
            throw new InvalidOperationException($"Version '{Id}' is not a Draft (status {Status}).");
        }
    }

    private static PlaybookVersion NewDraft(Guid playbookId, int number, Guid? parentVersionId, Guid createdBy, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(now),
            PlaybookId = playbookId,
            VersionNumber = number,
            ParentVersionId = parentVersionId,
            Status = VersionStatus.Draft,
            CreatedBy = createdBy,
            CreatedAt = now,
            UpdatedAt = now,
        };

    private void AddGroups(IReadOnlyList<Guid> groupIds)
    {
        if (groupIds.Distinct().Count() != groupIds.Count)
        {
            throw new ArgumentException("Target groups must be distinct.", nameof(groupIds));
        }

        for (var i = 0; i < groupIds.Count; i++)
        {
            _targetGroups.Add(PlaybookVersionTargetGroup.Create(Id, groupIds[i], i + 1));
        }
    }
}

/// <summary>Child rows created by <see cref="PlaybookVersion.ReplaceContent"/>.</summary>
public sealed record VersionContentChanges(
    IReadOnlyList<PlaybookTask> AddedTasks,
    IReadOnlyList<PlaybookVersionTargetGroup> AddedGroups);
