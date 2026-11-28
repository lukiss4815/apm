using Apm.Application.Features.Users.ProvisionCurrentUser;
using Apm.Application.Interfaces;

namespace Apm.Api.Users;

/// <summary>Scoped <see cref="ICurrentUser"/>, filled by <see cref="UserProvisioningMiddleware"/> before controllers run.</summary>
public sealed class CurrentUserContext : ICurrentUser
{
    private ProvisionedUser? _user;

    public Guid Id => User.Id;
    public string DisplayName => User.DisplayName;
    public IReadOnlyList<string> Roles => User.Roles;

    private ProvisionedUser User => _user ?? throw new InvalidOperationException("No authenticated, provisioned user in this request.");

    internal void Set(ProvisionedUser user) => _user = user;
}
