using System.Net;
using Apm.Api.IntegrationTests.Infrastructure;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// CORS for the web app (authentication.md §3): the configured origin may call the API with a bearer token, reads the
/// exposed headers, and gets CORS headers on error responses too (401 from the authorization result handler, ProblemDetails
/// from the exception handler and the status code pages) – otherwise the browser hides the error body from the app.
/// </summary>
public sealed class CorsTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string WebOrigin = "http://localhost:4200";
    private const string ForeignOrigin = "http://evil.example";

    private static readonly string[] ExposedHeaders = ["Content-Disposition", "X-Content-Sha256", "Location", "Retry-After"];

    private ApiFactory? _factory;

    private ApiFactory Factory => _factory ?? throw new InvalidOperationException("Not initialized.");

    public async ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(
            await postgres.CreateDatabaseAsync(),
            settings: new Dictionary<string, string> { ["Cors:AllowedOrigins:0"] = WebOrigin });
        _ = _factory.Server;
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("GET", "authorization")]
    [InlineData("PUT", "authorization,content-type")]
    [InlineData("PATCH", "content-type,authorization")]
    [InlineData("DELETE", "authorization")]
    public async Task Preflight_from_the_web_origin_allows_the_method_and_the_authorization_header(string method, string headers)
    {
        using var response = await PreflightAsync(WebOrigin, method, headers);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(WebOrigin, Single(response, "Access-Control-Allow-Origin"));
        var allowedHeaders = Values(response, "Access-Control-Allow-Headers");
        foreach (var header in headers.Split(','))
        {
            Assert.Contains(header, allowedHeaders, StringComparer.OrdinalIgnoreCase);
        }

        Assert.Contains(method, Values(response, "Access-Control-Allow-Methods"), StringComparer.Ordinal);
        Assert.Equal("600", Single(response, "Access-Control-Max-Age"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"), "Tokens go in headers, not cookies: no credentials.");
    }

    [Fact]
    public async Task Preflight_for_a_header_outside_the_list_is_not_allowed()
    {
        using var response = await PreflightAsync(WebOrigin, "GET", "authorization,x-custom");

        // ASP.NET Core still answers with the origin; it lists only the allowed headers, and the browser then refuses the
        // request because x-custom is missing from Access-Control-Allow-Headers.
        var allowedHeaders = Values(response, "Access-Control-Allow-Headers");
        Assert.DoesNotContain("x-custom", allowedHeaders, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Preflight_from_a_foreign_origin_is_not_allowed()
    {
        using var response = await PreflightAsync(ForeignOrigin, "GET", "authorization");

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Headers"));
    }

    [Fact]
    public async Task A_request_from_the_web_origin_gets_the_origin_and_the_exposed_headers()
    {
        using var response = await SendAsync(HttpMethod.Get, "/api/v1/me", WebOrigin, user: "author");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertCorsHeaders(response);
    }

    [Fact]
    public async Task A_request_from_a_foreign_origin_gets_no_cors_headers()
    {
        using var response = await SendAsync(HttpMethod.Get, "/api/v1/me", ForeignOrigin, user: "author");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // CORS is enforced by the browser, not an authorization check
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Expose-Headers"));
    }

    [Theory]
    [InlineData("/api/v1/me", null, 401, "unauthorized")]                       // authorization result handler
    [InlineData("/api/v1/_test/admin", "author", 403, "forbidden")]             // authorization result handler
    [InlineData("/api/v1/_test/app-error", "author", 409, "playbook_archived")] // exception handler, AppException
    [InlineData("/api/v1/_test/throw", "author", 500, "internal_error")]        // exception handler, unhandled exception
    [InlineData("/api/v1/unknown", "author", 404, "not_found")]                 // status code pages
    public async Task Error_responses_carry_the_cors_headers(string path, string? user, int status, string code)
    {
        using var response = await SendAsync(HttpMethod.Get, path, WebOrigin, user);

        await Problem.AssertAsync(response, status, code);
        AssertCorsHeaders(response);
    }

    private static void AssertCorsHeaders(HttpResponseMessage response)
    {
        Assert.Equal(WebOrigin, Single(response, "Access-Control-Allow-Origin"));
        var exposed = Values(response, "Access-Control-Expose-Headers");
        foreach (var header in ExposedHeaders)
        {
            Assert.Contains(header, exposed, StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task<HttpResponseMessage> PreflightAsync(string origin, string method, string headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/me");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", headers);
        using var client = Factory.CreateClient();
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string origin, string? user)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Origin", origin);
        using var client = user is null ? Factory.CreateClient() : Factory.CreateClientAs(user);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string Single(HttpResponseMessage response, string header)
        => Assert.Single(response.Headers.GetValues(header));

    private static string[] Values(HttpResponseMessage response, string header)
        => response.Headers.TryGetValues(header, out var values)
            ? values.SelectMany(v => v.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).ToArray()
            : [];
}
