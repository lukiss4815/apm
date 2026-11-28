namespace Apm.Application.Interfaces;

/// <summary>The resolved local user of the current request (internal id, never raw token claims).</summary>
public interface ICurrentUser
{
    Guid Id { get; }
    string DisplayName { get; }

    /// <summary>Role snapshot, equal to the roles of the validated token of this request.</summary>
    IReadOnlyList<string> Roles { get; }
}
