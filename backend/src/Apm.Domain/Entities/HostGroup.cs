namespace Apm.Domain.Entities;

/// <summary>Name of an Ansible inventory group usable as a <c>hosts:</c> target. Name immutable; archived, never deleted.</summary>
public class HostGroup
{
    private HostGroup()
    {
        Name = string.Empty;
    }

    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public string? Description { get; private set; }
    public bool IsArchived { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
