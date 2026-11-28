using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Apm.Infrastructure.Persistence;

/// <summary>Applies pending EF Core migrations. The API calls it only in Development with the opt-in flag (AD-12).</summary>
public static class DatabaseMigrator
{
    public static async Task ApplyMigrationsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
