namespace Apm.Domain;

/// <summary>Internal application identity seeded by the initial migration (database.md §9). Has no external identity.</summary>
public static class SystemUser
{
    public static readonly Guid Id = new("00000000-0000-0000-0000-000000000001");
    public const string DisplayName = "APM System";
}
