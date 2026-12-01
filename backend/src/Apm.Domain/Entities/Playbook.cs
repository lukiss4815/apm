namespace Apm.Domain.Entities;

/// <summary>Identity of a playbook (name, description, creator). Archived, never deleted.</summary>
public class Playbook
{
    public const string NameField = "name";
    public const string DescriptionField = "description";

    private Playbook()
    {
        Name = string.Empty;
    }

    public Guid Id { get; private set; }
    public Guid OwnerId { get; private set; }
    public string Name { get; private set; }
    public string? Description { get; private set; }
    public bool IsArchived { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Last activity on the playbook (database.md §6).</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>A new playbook. The content rules (name, description) are level 1, checked by the Application layer.</summary>
    public static Playbook Create(Guid ownerId, string name, string? description, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(now),
            OwnerId = ownerId,
            Name = name,
            Description = description,
            CreatedAt = now,
            UpdatedAt = now,
        };

    /// <summary>
    /// Sets name and description and returns the changed fields (<c>name</c>, <c>description</c>, in that order). Nothing
    /// changed → empty list and <see cref="UpdatedAt"/> untouched (workflow.md §7).
    /// </summary>
    public IReadOnlyList<string> Update(string name, string? description, DateTimeOffset now)
    {
        EnsureActive();
        var changed = new List<string>(2);
        if (!string.Equals(Name, name, StringComparison.Ordinal))
        {
            Name = name;
            changed.Add(NameField);
        }

        if (!string.Equals(Description, description, StringComparison.Ordinal))
        {
            Description = description;
            changed.Add(DescriptionField);
        }

        if (changed.Count > 0)
        {
            UpdatedAt = now;
        }

        return changed;
    }

    /// <summary>Irreversible (trigger <c>playbooks_guard</c>).</summary>
    public void Archive(DateTimeOffset now)
    {
        EnsureActive();
        IsArchived = true;
        UpdatedAt = now;
    }

    /// <summary>Records activity on one of its versions (create, save or discard a Draft, …).</summary>
    public void Touch(DateTimeOffset now)
    {
        EnsureActive();
        UpdatedAt = now;
    }

    private void EnsureActive()
    {
        if (IsArchived)
        {
            throw new InvalidOperationException($"Playbook '{Id}' is archived.");
        }
    }
}
