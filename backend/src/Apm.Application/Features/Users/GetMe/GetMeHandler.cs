using Apm.Application.Interfaces;

namespace Apm.Application.Features.Users.GetMe;

public sealed record MeDto(Guid Id, string? Email, string DisplayName, IReadOnlyList<string> Roles);

/// <summary><c>GET /me</c>: the current user's profile and role snapshot (provisioned before this handler runs).</summary>
public sealed class GetMeHandler(ICurrentUser currentUser, IUserRepository users)
{
    public async Task<MeDto> HandleAsync(CancellationToken cancellationToken)
    {
        var user = await users.GetByIdAsync(currentUser.Id, cancellationToken)
                   ?? throw new InvalidOperationException("The current user was not provisioned.");

        return new MeDto(user.Id, user.Email, user.DisplayName, user.Roles);
    }
}
