using Apm.Domain.Entities;

namespace Apm.Domain.Tests;

/// <summary>Write rule of the local profile (authentication.md §4.1 steps 5–6).</summary>
public class UserTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private static User NewUser() => User.Create("https://idp", "sub", "Anna", "anna@apm.local", ["Author", "Reviewer"], T0);

    [Fact]
    public void Create_keeps_only_apm_roles_in_canonical_order_and_adds_the_identity()
    {
        var user = User.Create("https://idp", "sub", "Anna", null, ["Reviewer", "default-roles-apm", "Author", "Author"], T0);

        Assert.Equal(["Author", "Reviewer"], user.Roles);
        Assert.Equal(T0, user.LastSeenAt);
        var identity = Assert.Single(user.Identities);
        Assert.Equal(("https://idp", "sub"), (identity.Issuer, identity.Subject));
    }

    [Fact]
    public void Nothing_is_written_when_profile_and_roles_are_unchanged_within_five_minutes()
    {
        var user = NewUser();

        Assert.False(user.SyncFromToken("Anna", "anna@apm.local", ["Reviewer", "Author"], T0.AddMinutes(5)));
        Assert.Equal(T0, user.LastSeenAt);
    }

    [Fact]
    public void Last_seen_is_written_when_older_than_five_minutes()
    {
        var user = NewUser();
        var later = T0.AddMinutes(5).AddSeconds(1);

        Assert.True(user.SyncFromToken("Anna", "anna@apm.local", ["Author", "Reviewer"], later));
        Assert.Equal(later, user.LastSeenAt);
    }

    [Theory]
    [InlineData("Anna Changed", "anna@apm.local", "Author,Reviewer")]
    [InlineData("Anna", "new@apm.local", "Author,Reviewer")]
    [InlineData("Anna", null, "Author,Reviewer")]
    [InlineData("Anna", "anna@apm.local", "Author")]
    [InlineData("Anna", "anna@apm.local", "Author,Reviewer,Admin")]
    public void Any_profile_or_role_difference_writes_all_fields(string displayName, string? email, string roles)
    {
        var user = NewUser();
        var now = T0.AddSeconds(10);

        Assert.True(user.SyncFromToken(displayName, email, roles.Split(','), now));
        Assert.Equal(displayName, user.DisplayName);
        Assert.Equal(email, user.Email);
        Assert.Equal(AppRoles.Normalize(roles.Split(',')), user.Roles);
        Assert.Equal(now, user.LastSeenAt);
    }

    [Fact]
    public void Blank_display_name_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => User.Create("https://idp", "sub", " ", null, [], T0));
    }
}
