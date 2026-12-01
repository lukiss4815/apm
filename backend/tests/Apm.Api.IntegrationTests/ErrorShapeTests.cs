using System.Net;
using System.Text;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Apm.Api.IntegrationTests;

/// <summary>B1 acceptance 5 / api.md §6.1: every error source returns ProblemDetails with <c>code</c> and <c>traceId</c>.</summary>
public sealed class ErrorShapeTests(TestHostFixture host) : IClassFixture<TestHostFixture>
{
    private const string BodyUrl = "/api/v1/_test/body";

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static Dictionary<string, string[]> Errors(JsonElement problem)
        => problem.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;

    [Fact]
    public async Task Malformed_json_returns_400_with_the_body_key()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.PostAsync(BodyUrl, Json("not json"), TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal([""], errors.Keys);
        Assert.DoesNotContain(errors.Keys, k => k.StartsWith('$') || k.Equals("request", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Empty_body_returns_400_with_the_body_key()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.PostAsync(BodyUrl, Json(string.Empty), TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal([""], errors.Keys);
    }

    [Fact]
    public async Task Wrong_json_type_is_keyed_by_the_camel_case_json_path_without_dollar()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.PostAsync(
            BodyUrl, Json("""{"name":"ok","tasks":[{"name":"t","position":"one"}]}"""), TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal(["tasks[0].position"], errors.Keys);
    }

    [Fact]
    public async Task Attribute_errors_use_contract_keys_not_csharp_names()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.PostAsync(
            BodyUrl, Json("""{"name":"this name is far too long","tasks":[{"position":1}]}"""), TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal(["name", "tasks[0].name"], errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Valid_body_passes_model_binding()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.PostAsync(BodyUrl, Json("""{"name":"ok","tasks":[{"name":"t","position":1}]}"""), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Admin_policy_endpoint_returns_403_for_author_and_200_for_admin()
    {
        using var author = host.Factory.CreateClientAs("author");
        using var admin = host.Factory.CreateClientAs("admin");

        using var forbidden = await author.GetAsync("/api/v1/_test/admin", TestContext.Current.CancellationToken);
        using var allowed = await admin.GetAsync("/api/v1/_test/admin", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(forbidden, 403, "forbidden");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task Missing_authentication_returns_401_problem()
    {
        using var client = host.Factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/_test/admin", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 401, "unauthorized");
    }

    [Fact]
    public async Task App_exception_with_a_contract_code_maps_to_its_status_and_detail()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.GetAsync("/api/v1/_test/app-error", TestContext.Current.CancellationToken);

        var problem = await Problem.AssertAsync(response, 409, "playbook_archived");
        Assert.Equal("The playbook is archived.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task App_exception_with_an_unknown_code_becomes_500_internal_error_without_detail_and_is_logged()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.GetAsync("/api/v1/_test/app-error-unknown", TestContext.Current.CancellationToken);

        var problem = await Problem.AssertAsync(response, 500, "internal_error");
        Assert.False(problem.TryGetProperty("detail", out _));
        var body = problem.GetRawText();
        Assert.DoesNotContain("playbook_locked", body, StringComparison.Ordinal);
        Assert.DoesNotContain("lock detail", body, StringComparison.Ordinal);

        var logged = Assert.Single(host.Factory.Logs.Entries, e => e.Message.Contains("'playbook_locked'", StringComparison.Ordinal));
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, logged.Level);
        Assert.Equal("Apm.Api.Errors.ApiExceptionHandler", logged.Category);
    }

    [Fact]
    public async Task Check_constraint_violation_becomes_500_internal_error_and_is_logged_as_an_error()
    {
        // api.md §6.2: a CHECK violation means level 1 let an invalid value through (a bug) – never a 4xx.
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.GetAsync("/api/v1/_test/check-violation", TestContext.Current.CancellationToken);

        var problem = await Problem.AssertAsync(response, 500, "internal_error");
        Assert.DoesNotContain("playbooks_name_not_blank", problem.GetRawText(), StringComparison.Ordinal);
        var logged = Assert.Single(host.Factory.Logs.Entries, e => e.Exception is Application.Common.Exceptions.DatabaseCheckViolationException);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, logged.Level);
        Assert.Equal("Apm.Api.Errors.ApiExceptionHandler", logged.Category);
    }

    [Fact]
    public async Task Unmapped_trigger_error_becomes_500_internal_error_and_is_logged_as_an_error()
    {
        // A trigger the use case does not map (e.g. an immutable-row guard) is a bug, not a race: 500 (api.md §6.2).
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.GetAsync("/api/v1/_test/trigger-unmapped", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 500, "internal_error");
        var logged = Assert.Single(host.Factory.Logs.Entries, e => e.Exception is Application.Common.Exceptions.DatabaseTriggerException);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, logged.Level);
    }

    [Fact]
    public void Error_catalog_equals_the_contract_error_codes()
    {
        var contract = ContractErrorCodes();
        var constants = typeof(Apm.Application.Common.Errors.ErrorCodes)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(contract.Order(StringComparer.Ordinal), constants.Order(StringComparer.Ordinal));
        Assert.Equal(contract.Order(StringComparer.Ordinal), Apm.Api.Errors.ErrorCatalog.KnownCodes.Order(StringComparer.Ordinal));
    }

    /// <summary>The <c>ErrorCode</c> enum of agent-docs/reference/openapi.yaml.</summary>
    private static List<string> ContractErrorCodes()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var lines = File.ReadAllLines(Path.Combine(dir.FullName, "agent-docs", "reference", "openapi.yaml"));
        var start = Array.FindIndex(lines, l => l.TrimEnd() == "    ErrorCode:");
        Assert.True(start >= 0, "ErrorCode schema not found in openapi.yaml");
        var enumLine = Array.FindIndex(lines, start, l => l.Trim() == "enum:");
        return lines.Skip(enumLine + 1)
            .TakeWhile(l => l.TrimStart().StartsWith("- ", StringComparison.Ordinal))
            .Select(l => l.Trim()[2..].Trim())
            .ToList();
    }

    [Fact]
    public async Task Unknown_route_returns_404_not_found()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.GetAsync("/api/v1/does-not-exist", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 404, "not_found");
    }

    [Fact]
    public async Task Unknown_route_without_token_is_still_404()
    {
        using var client = host.Factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/does-not-exist", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 404, "not_found");
    }

    [Fact]
    public async Task Wrong_method_returns_405_method_not_allowed()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.DeleteAsync("/api/v1/me", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 405, "method_not_allowed");
    }

    [Fact]
    public async Task Wrong_content_type_returns_415_unsupported_media_type()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.PostAsync(
            BodyUrl, new StringContent("""{"name":"ok"}""", Encoding.UTF8, "text/plain"), TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 415, "unsupported_media_type");
    }

    [Fact]
    public async Task Unhandled_exception_returns_500_internal_error_without_details()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.GetAsync("/api/v1/_test/throw", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 500, "internal_error");
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hunter2", body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
    }

    /// <summary>
    /// Body over 1 MB → 413 payload_too_large. Runs against a REAL Kestrel host (the default test server does not apply
    /// Kestrel limits); the test asserts that the server really is Kestrel and that the request goes over HTTP.
    /// </summary>
    [Fact]
    public async Task Body_over_one_megabyte_returns_413_on_real_kestrel_host()
    {
        await using var factory = new ApiFactory(host.Factory.ConnectionString);
        factory.UseKestrel(0);
        factory.StartServer();

        var server = factory.Services.GetRequiredService<IServer>();
        Assert.IsNotType<TestServer>(server);
        Assert.Equal("KestrelServerImpl", server.GetType().Name);
        Assert.Equal(1024 * 1024, factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<KestrelServerOptions>>().Value.Limits.MaxRequestBodySize);

        Uri baseAddress;
        using (var factoryClient = factory.CreateClient())
        {
            baseAddress = factoryClient.BaseAddress!;
        }

        Assert.Equal("http", baseAddress.Scheme);
        Assert.NotEqual(80, baseAddress.Port); // a real, dynamically bound Kestrel port, not the in-memory server

        // A plain socket client against the Kestrel address. Expect: 100-continue (as curl sends for large bodies) with a
        // generous timeout: Kestrel rejects the declared Content-Length before the client uploads, so the client reliably
        // reads the 413 instead of a connection reset in the middle of the upload.
        using var client = new HttpClient(new SocketsHttpHandler { Expect100ContinueTimeout = TimeSpan.FromSeconds(30) })
        {
            BaseAddress = baseAddress,
        };
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, "author");

        // Warm up (first request provisions the user), so the measured request only exercises the body limit.
        using (var warmUp = await client.GetAsync("/api/v1/me", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, warmUp.StatusCode);
        }

        var payload = "{\"name\":\"" + new string('x', 1536 * 1024) + "\"}";
        using var request = new HttpRequestMessage(HttpMethod.Post, BodyUrl) { Content = Json(payload) };
        request.Headers.ExpectContinue = true;
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 413, "payload_too_large");

        // Just under the limit is accepted by Kestrel (and then rejected by model validation as too long a name).
        var small = "{\"name\":\"" + new string('x', 1000 * 1024) + "\"}";
        using var smallResponse = await client.PostAsync(BodyUrl, Json(small), TestContext.Current.CancellationToken);
        await Problem.AssertAsync(smallResponse, 400, "validation_failed");
    }
}
