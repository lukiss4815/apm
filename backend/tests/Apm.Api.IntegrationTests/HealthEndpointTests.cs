using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Apm.Api.IntegrationTests;

public class HealthEndpointTests
{
    // Smoke test: the API host starts and liveness answers without any external dependency.
    [Fact]
    public async Task Live_returns_healthy()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // A missing or malformed connection string is a readiness failure (503), not an unhandled exception (500).
    [Theory]
    [InlineData("")]
    [InlineData("Hots=postgres;Database=apm")]
    public async Task Ready_returns_unhealthy_when_connection_string_is_missing_or_malformed(string connectionString)
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:Apm", connectionString));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
