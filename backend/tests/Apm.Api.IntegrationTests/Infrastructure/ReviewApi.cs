using System.Data.Common;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>Helpers for the review queue, reviews and the audit log (B5) – everything through the API.</summary>
public static class ReviewApi
{
    /// <summary>A new playbook of <paramref name="user"/> whose v1 is InReview; returns (playbookId, versionId).</summary>
    public static async Task<(Guid PlaybookId, Guid VersionId)> CreateInReviewAsync(this PlaybookApi api, IReadOnlyList<Guid> groups, string user = "author")
    {
        var (playbookId, versionId) = await api.CreateGoldenDraftAsync(groups, user);
        await api.ValidateOkAsync(versionId, user);
        await api.SubmitOkAsync(versionId, user);
        return (playbookId, versionId);
    }

    /// <summary>submitVersion that must answer 200.</summary>
    public static async Task<JsonElement> SubmitOkAsync(this PlaybookApi api, Guid versionId, string user = "author")
        => await ExpectAsync(await api.SubmitAsync(versionId, user), HttpStatusCode.OK);

    public static Task<HttpResponseMessage> ReviewAsync(this PlaybookApi api, Guid versionId, string user, string? decision = "Approved", string? comment = null)
        => api.SendAsync(user, HttpMethod.Post, $"/api/v1/versions/{versionId}/reviews", new { decision, comment });

    /// <summary>createReview that must answer 201.</summary>
    public static async Task<JsonElement> ReviewOkAsync(this PlaybookApi api, Guid versionId, string user = "reviewer", string decision = "Approved", string? comment = null)
        => await ExpectAsync(await api.ReviewAsync(versionId, user, decision, comment), HttpStatusCode.Created);

    /// <summary>createReview with a literal body (wrong JSON types, missing properties, escapes).</summary>
    public static async Task<HttpResponseMessage> ReviewRawAsync(this PlaybookApi api, Guid versionId, string user, string json, string contentType = "application/json")
    {
        using var client = api.As(user);
        using var content = new StringContent(json, Encoding.UTF8, contentType);
        return await client.PostAsync($"/api/v1/versions/{versionId}/reviews", content, TestContext.Current.CancellationToken);
    }

    public static async Task<IReadOnlyList<JsonElement>> PendingAsync(this PlaybookApi api, string user = "reviewer")
        => (await api.GetAsync("/api/v1/reviews/pending", user)).EnumerateArray().ToList();

    /// <summary>listAuditEvents that must answer 200.</summary>
    public static Task<JsonElement> AuditAsync(this PlaybookApi api, string query, string user = "admin")
        => api.GetAsync($"/api/v1/audit-events{query}", user);

    public static IReadOnlyList<JsonElement> Items(JsonElement page) => page.GetProperty("items").EnumerateArray().ToList();

    /// <summary>The error keys of a 400.</summary>
    public static string[] ErrorKeys(JsonElement problem) => problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

    public static string[] PropertyNames(JsonElement element) => element.EnumerateObject().Select(p => p.Name).ToArray();

    private static async Task<JsonElement> ExpectAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == status, $"{response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {text}");
            return JsonDocument.Parse(text).RootElement.Clone();
        }
    }
}

/// <summary>Records the SQL commands of a host while <see cref="CountAsync"/> runs (no N+1 queries).</summary>
public sealed class CommandRecorder : DbCommandInterceptor
{
    private int _count;

    /// <summary>Number of commands the host sent during <paramref name="request"/>.</summary>
    public async Task<int> CountAsync(Func<Task> request)
    {
        Interlocked.Exchange(ref _count, 0);
        await request();
        return Volatile.Read(ref _count);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return ValueTask.FromResult(result);
    }
}
