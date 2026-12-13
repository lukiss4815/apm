using System.Globalization;
using System.Net;
using Apm.Api.IntegrationTests.Infrastructure;
using Apm.Api.RateLimiting;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// Rate limits of api.md §9 with their contract values (validation 10/min fixed window, preview 120/min sliding window),
/// partitioned by the token's <c>sub</c>, at step 1c of api.md §3: after authorization (401/403 never count and never become
/// 429), before everything else (requests ending in 404/400/409 count). A rejection is 429 <c>rate_limited</c>
/// ProblemDetails with <c>Retry-After</c>. Each test has its own host, so its partitions start empty.
/// </summary>
public sealed class RateLimitTests(PostgresContainerFixture postgres)
{
    private async Task<(ApiFactory Factory, PlaybookApi Api, Guid Group)> HostAsync()
    {
        var factory = new ApiFactory(
            await postgres.CreateDatabaseAsync(),
            settings: new Dictionary<string, string>
            {
                ["RateLimiting:Validation:PermitLimit"] = "10",
                ["RateLimiting:Preview:PermitLimit"] = "120",
            });
        var api = new PlaybookApi(factory);
        await api.ImportModulesAsync();
        return (factory, api, await api.CreateGroupAsync("web"));
    }

    [Fact]
    public async Task Eleventh_validation_in_a_minute_is_429_with_retry_after_and_only_that_user_is_limited()
    {
        var (factory, api, group) = await HostAsync();
        await using var host = factory;
        var (_, versionId) = await api.CreateGoldenDraftAsync([group]);

        // 10 requests reach the limiter: 5 validations (200) and 5 for a missing version (404) – all count.
        for (var i = 0; i < 5; i++)
        {
            await api.ValidateOkAsync(versionId);
            using var missing = await api.ValidateAsync(Guid.NewGuid());
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        using var limited = await api.ValidateAsync(versionId);

        var problem = await Problem.AssertAsync(limited, 429, "rate_limited");
        Assert.True(problem.TryGetProperty("traceId", out _));
        var retryAfter = int.Parse(limited.Headers.GetValues("Retry-After").Single(), CultureInfo.InvariantCulture);
        Assert.InRange(retryAfter, 1, 60);
        Assert.Equal(10L, await api.RunCountAsync(versionId)); // the rejected request stored nothing

        // Other users have their own partition; the role check (403) runs before the limiter; reading is not limited.
        using (var other = await api.ValidateAsync(Guid.NewGuid(), "author2"))
        {
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        }

        for (var i = 0; i < 12; i++)
        {
            using var reviewer = await api.ValidateAsync(versionId, "reviewer");
            await Problem.AssertAsync(reviewer, 403, "forbidden");
        }

        Assert.Equal(10, (await api.ListValidationsAsync(versionId)).GetArrayLength());
        using (var unauthenticated = await factory.CreateClient().PostAsync($"/api/v1/versions/{versionId}/validations", null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        }

        // Submit and preview are not part of the validation limit.
        using (var preview = await api.SendAsync("author", HttpMethod.Post, $"/api/v1/versions/{versionId}/preview", new { targetGroupIds = new[] { group }, become = false, gatherFacts = true, tasks = Array.Empty<object>() }))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        }
    }

    [Fact]
    public async Task Request_121_of_preview_in_a_minute_is_429_also_for_a_malformed_body()
    {
        var (factory, api, group) = await HostAsync();
        await using var host = factory;
        var versionId = PlaybookApi.VersionIdOf(await api.CreatePlaybookAsync([group]));
        var body = new { targetGroupIds = new[] { group }, become = false, gatherFacts = true, tasks = Array.Empty<object>() };

        for (var i = 0; i < 119; i++)
        {
            using var ok = await api.SendAsync("author", HttpMethod.Post, $"/api/v1/versions/{versionId}/preview", body);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using (var malformed = await api.SendAsync("author", HttpMethod.Post, $"/api/v1/versions/{versionId}/preview", new { become = "yes" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode); // the 120th request counts although it is a 400
        }

        using var limited = await api.SendAsync("author", HttpMethod.Post, $"/api/v1/versions/{versionId}/preview", body);

        await Problem.AssertAsync(limited, 429, "rate_limited");
        Assert.InRange(int.Parse(limited.Headers.GetValues("Retry-After").Single(), CultureInfo.InvariantCulture), 1, 60);

        // The limit is per user and per policy.
        using (var other = await api.SendAsync("author2", HttpMethod.Post, $"/api/v1/versions/{versionId}/preview", body))
        {
            Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        }

        await api.ValidateOkAsync(versionId);
    }

    [Theory]
    [InlineData("RateLimiting:Validation:PermitLimit", "0", "RateLimiting:Validation:PermitLimit must be a whole number from 1 to 100000 (env RateLimiting__Validation__PermitLimit), but is '0'.")]
    [InlineData("RateLimiting:Validation:WindowSeconds", "abc", "RateLimiting:Validation:WindowSeconds must be a whole number from 1 to 3600 (env RateLimiting__Validation__WindowSeconds), but is 'abc'.")]
    [InlineData("RateLimiting:Preview:SegmentsPerWindow", "61", "RateLimiting:Preview:SegmentsPerWindow must be a whole number from 1 to WindowSeconds (env RateLimiting__Preview__SegmentsPerWindow), but is '61'.")]
    public async Task Invalid_settings_fail_at_startup_with_a_clear_message(string key, string value, string expected)
    {
        await using var factory = new ApiFactory("Host=unused.invalid;Database=apm", applyMigrations: false, settings: new Dictionary<string, string> { [key] = value });

        var error = StartupFailure.AssertOptionsInvalid<RateLimitingOptions>(factory);

        Assert.Equal(expected, Assert.Single(error.Failures));
    }

    [Fact]
    public void Defaults_are_the_contract_values()
    {
        var options = new RateLimitingOptions();

        Assert.Equal((10, 60), (options.Validation.PermitLimit, options.Validation.WindowSeconds));
        Assert.Equal((120, 60, 6), (options.Preview.PermitLimit, options.Preview.WindowSeconds, options.Preview.SegmentsPerWindow));
    }
}
