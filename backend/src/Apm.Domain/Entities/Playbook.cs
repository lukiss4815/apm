namespace Apm.Domain.Entities;

/// <summary>Identity of a playbook (name, description, creator). Archived, never deleted.</summary>
public class Playbook
{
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
}
