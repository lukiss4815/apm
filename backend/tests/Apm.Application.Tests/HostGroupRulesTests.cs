using Apm.Application.Features.HostGroups;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Tests;

public sealed class HostGroupRulesTests
{
    [Theory]
    [InlineData("web")]
    [InlineData("db_1")]
    [InlineData("a")]
    public void Valid_names(string name) => Assert.Null(HostGroupName.Validate(name));

    [Theory]
    [InlineData("all")]
    [InlineData("ungrouped")]
    [InlineData("localhost")]
    public void Reserved_names_are_rejected(string name)
        => Assert.Equal($"The name '{name}' is reserved by Ansible.", HostGroupName.Validate(name));

    [Theory]
    [InlineData("Web")]
    [InlineData("1web")]
    [InlineData("web-servers")]
    [InlineData("{{x}}")]
    [InlineData("web\n")]
    [InlineData("a234567890123456789012345678901234567890123456789012345678901234")]
    public void Malformed_names_are_rejected(string name)
        => Assert.StartsWith("The name must start with a lowercase letter", HostGroupName.Validate(name), StringComparison.Ordinal);

    [Fact]
    public void Allowed_actions_are_update_and_archive_for_admin_on_active_groups_only()
    {
        var active = HostGroup.Create("web", null, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        var archived = HostGroup.Create("db", null, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        archived.Archive(DateTimeOffset.UnixEpoch);

        Assert.Equal(["Update", "Archive"], HostGroupPermissions.AllowedActions(new User([AppRoles.Admin]), active));
        Assert.Empty(HostGroupPermissions.AllowedActions(new User([AppRoles.Admin]), archived));
        Assert.Empty(HostGroupPermissions.AllowedActions(new User([AppRoles.Author, AppRoles.Reviewer]), active));
    }

    [Fact]
    public void An_archived_group_cannot_change_again()
    {
        var group = HostGroup.Create("web", null, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        group.Archive(DateTimeOffset.UnixEpoch);

        Assert.Throws<InvalidOperationException>(() => group.Archive(DateTimeOffset.UnixEpoch));
        Assert.Throws<InvalidOperationException>(() => group.UpdateDescription("x", DateTimeOffset.UnixEpoch));
    }

    private sealed class User(IReadOnlyList<string> roles) : ICurrentUser
    {
        public Guid Id { get; } = Guid.NewGuid();
        public string DisplayName => "Test";
        public IReadOnlyList<string> Roles { get; } = roles;
    }
}
