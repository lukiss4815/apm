namespace Apm.Api.Auth;

/// <summary>Role policies (authentication.md §3). Resource rules are checked in the Application layer.</summary>
public static class AuthPolicies
{
    public const string RequireAuthor = nameof(RequireAuthor);
    public const string RequireReviewer = nameof(RequireReviewer);
    public const string RequireAdmin = nameof(RequireAdmin);
}
