namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>Class fixture: one API host with <see cref="TestAuthHandler"/> on its own database, shared by the tests of a class.</summary>
public sealed class TestHostFixture(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private ApiFactory? _factory;

    public ApiFactory Factory => _factory ?? throw new InvalidOperationException("Not initialized.");

    public async ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(await postgres.CreateDatabaseAsync());
        _ = _factory.Server; // start the host (applies the migrations)
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }
}
