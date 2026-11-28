using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Apm.Infrastructure.Persistence;

/// <summary>
/// Used only by the <c>dotnet ef</c> tools. <c>migrations add</c> needs no database; <c>database update</c> reads the
/// connection string from <c>ConnectionStrings__Apm</c> (docker.md §7.1). Contains no credentials.
/// </summary>
internal sealed class AppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Apm")
                               ?? "Host=localhost;Port=5432;Database=apm;Username=apm";
        var options = new DbContextOptionsBuilder<AppDbContext>();
        DependencyInjection.ConfigureDbContext(options, connectionString);
        return new AppDbContext(options.Options);
    }
}
