using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apm.AnsibleTooling.ModuleDocs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// The real <c>POST /v1/module-docs</c> against the installed ansible-doc (B2 verification, inside the tooling image).
/// </summary>
public sealed class ModuleDocsHttpTests : IAsyncLifetime
{
    private readonly string _workRoot = Path.Combine(Path.GetTempPath(), "apm-docs-work-" + Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program>? _factory;

    private WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Not initialized.");

    public ValueTask InitializeAsync()
    {
        if (AnsibleEnvironment.Available)
        {
            // The CI `docker run` has no /work tmpfs; the test work root lives under /tmp.
            Directory.CreateDirectory(_workRoot);
            _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("Tooling:WorkRoot", _workRoot));
        }

        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
            Directory.Delete(_workRoot, recursive: true);
        }
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task The_21_modules_return_their_doc_objects_untruncated_and_equal_to_the_fixture()
    {
        var modules = AnsibleEnvironment.FixtureModules();
        Assert.Equal(21, modules.Count);

        using var response = await Factory.CreateClient().PostAsJsonAsync("/v1/module-docs", new { modules }, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonNode.Parse(text)!.AsObject();
        Assert.Equal(["ansibleCore", "docs", "missing"], body.Select(p => p.Key));
        Assert.Equal("2.22.0", body["ansibleCore"]!.GetValue<string>());
        Assert.Empty(body["missing"]!.AsArray());

        var docs = body["docs"]!.AsObject();
        Assert.Equal(modules, docs.Select(d => d.Key));
        foreach (var (fqcn, doc) in docs)
        {
            // Only the doc object: its siblings examples, metadata and return never leave the service.
            Assert.True(doc!["short_description"] is not null, fqcn);
            Assert.True(doc["options"] is JsonObject, fqcn);
            Assert.Null(doc["examples"]);
            Assert.Null(doc["return"]);
            Assert.Null(doc["metadata"]);
        }

        // ≈ 166 KB for the 21 modules: well beyond any default buffer – and identical to the committed fixture.
        Assert.True(Encoding.UTF8.GetByteCount(docs.ToJsonString()) > 100_000);
        var fixture = JsonNode.Parse(await File.ReadAllTextAsync(AnsibleEnvironment.FixturePath, TestContext.Current.CancellationToken));
        Assert.True(JsonNode.DeepEquals(fixture, docs), "The recorded fixture differs from the live ansible-doc output; regenerate it (backend/tests/Fixtures/README.md).");
    }

    /// <summary>#32: ansible-doc gets a HOME of its own in the work root, deleted with the request.</summary>
    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task Two_requests_never_share_a_home_and_leave_nothing_behind()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = Factory.CreateClient();
        var requests = Task.WhenAll(Enumerable.Range(0, 2).Select(_ => client.PostAsJsonAsync("/v1/module-docs", new { modules = AnsibleEnvironment.FixtureModules() }, ct)));

        var moments = await ToolHomeProbe.WatchAsync(_workRoot, requests, ct);

        Assert.All(await requests, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var samples = moments.SelectMany(m => m).ToList();
        Assert.Equal(2, samples.Select(s => s.Home).Distinct().Count());
        Assert.All(samples, s =>
        {
            Assert.Equal("ansible-doc", s.Tool);
            Assert.Matches($"^{_workRoot}/[0-9a-f-]{{36}}/home$", s.Home);
        });
        Assert.Contains(samples, s => s.Exists);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_workRoot));
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task An_unknown_module_is_reported_in_missing()
    {
        using var response = await Factory.CreateClient().PostAsJsonAsync(
            "/v1/module-docs", new { modules = new[] { "ansible.builtin.copy", "ansible.builtin.does_not_exist" } }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["ansible.builtin.copy"], body.RootElement.GetProperty("docs").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["ansible.builtin.does_not_exist"], body.RootElement.GetProperty("missing").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task Only_unknown_modules_give_an_empty_docs_object()
    {
        using var response = await Factory.CreateClient().PostAsJsonAsync(
            "/v1/module-docs", new { modules = new[] { "ansible.builtin.does_not_exist" } }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(body.RootElement.GetProperty("docs").EnumerateObject());
        Assert.Equal(["ansible.builtin.does_not_exist"], body.RootElement.GetProperty("missing").EnumerateArray().Select(e => e.GetString()));
    }

    [Theory(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    [InlineData("""{"modules": ["ansible.builtin.copy; id"]}""")]
    [InlineData("""{"modules": ["ansible.builtin.copy", "ansible.builtin.co py"]}""")]
    [InlineData("""{"modules": ["$(id).builtin.copy"]}""")]
    [InlineData("""{"modules": ["--help.x.y"]}""")]
    [InlineData("""{"modules": []}""")]
    [InlineData("""{"modules": ["a.b.c", "a.b.c"]}""")]
    [InlineData("""{}""")]
    [InlineData("""not json""")]
    public async Task Invalid_request_is_400_problem_before_any_process_starts(string json)
    {
        var runner = new ModuleDocsEndpointTests.CountingRunner(new(0, "{}", string.Empty, false, false, TimeSpan.Zero));
        await using var factory = Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IAnsibleDocRunner>(runner)));

        using var response = await factory.CreateClient().PostAsync(
            "/v1/module-docs", new StringContent(json, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, runner.Calls);
    }
}
