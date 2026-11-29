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

    public static HostGroup Create(string name, string? description, Guid createdBy, DateTimeOffset now)
    {
        var error = HostGroupName.Validate(name);
        if (error is not null)
        {
            throw new ArgumentException(error, nameof(name));
        }

        return new HostGroup
        {
            Id = Guid.CreateVersion7(now),
            Name = name,
            Description = description,
            CreatedBy = createdBy,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>
    /// Sets the description. Returns <c>false</c> (and changes nothing, not even <see cref="UpdatedAt"/>) when it already
    /// has this value – the same rule as a module PATCH with the current value (D-12).
    /// </summary>
    public bool UpdateDescription(string? description, DateTimeOffset now)
    {
        EnsureActive();
        if (string.Equals(Description, description, StringComparison.Ordinal))
        {
            return false;
        }

        Description = description;
        UpdatedAt = now;
        return true;
    }

    public void Archive(DateTimeOffset now)
    {
        EnsureActive();
        IsArchived = true;
        UpdatedAt = now;
    }

    private void EnsureActive()
    {
        if (IsArchived)
        {
            throw new InvalidOperationException($"Host group '{Name}' is archived.");
        }
    }
}
