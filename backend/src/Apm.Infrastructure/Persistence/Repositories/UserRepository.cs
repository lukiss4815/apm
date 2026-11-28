using Apm.Application.Interfaces;
using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Persistence.Repositories;

internal sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public Task<User?> FindByIdentityAsync(string issuer, string subject, CancellationToken cancellationToken)
        => db.Users
            .Where(u => u.Identities.Any(i => i.Issuer == issuer && i.Subject == subject))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
        => db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, cancellationToken);

    public void Add(User user) => db.Users.Add(user);
}
