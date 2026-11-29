using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apm.AnsibleTooling.Contracts;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Apm.Infrastructure.Tooling;

/// <summary>
/// HTTP client of the tooling service (ansible-integration.md §7.1). Error mapping: 500/503 and connection failures →
/// <c>ansible_service_unavailable</c>; 504 and the client's own timeout → <c>ansible_service_timeout</c>; 400 means the API
/// sent something it should have rejected itself → logged as an error and surfaced as 500 <c>internal_error</c>.
/// </summary>
public sealed partial class AnsibleToolingClient(HttpClient http, ILogger<AnsibleToolingClient> logger) : IAnsibleTooling
{
    /// <summary>Name of the <see cref="HttpClient"/> registration (tests replace its primary handler).</summary>
    public const string HttpClientName = "AnsibleTooling";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ModuleDocs> GetModuleDocsAsync(IReadOnlyList<string> fqcns, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () => http.PostAsJsonAsync("v1/module-docs", new ModuleDocsRequest(fqcns), JsonOptions, cancellationToken),
            cancellationToken);

        var body = await ReadAsync<ModuleDocsResponse>(response, cancellationToken);
        if (string.IsNullOrWhiteSpace(body?.AnsibleCore) || body.Docs is null || body.Missing is null)
        {
            LogInvalidResponse(logger, "module-docs");
            throw Unavailable();
        }

        var docs = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var (fqcn, doc) in body.Docs)
        {
            if (doc.ValueKind != JsonValueKind.Object)
            {
                LogInvalidResponse(logger, "module-docs");
                throw Unavailable();
            }

            docs[fqcn] = JsonNode.Parse(doc.GetRawText())!.AsObject();
        }

        return new ModuleDocs(body.AnsibleCore, docs, body.Missing);
    }

    private async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> send, CancellationToken cancellationToken)
    {
        try
        {
            return await send();
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient.Timeout elapsed (not a client disconnect).
            LogTimeout(logger, ex);
            throw new AppException(ErrorCodes.AnsibleServiceTimeout, "The Ansible tooling service did not respond in time.");
        }
        catch (HttpRequestException ex)
        {
            LogUnreachable(logger, ex);
            throw Unavailable();
        }
    }

    private async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.OK:
                try
                {
                    return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken);
                }
                catch (JsonException)
                {
                    LogInvalidResponse(logger, response.RequestMessage?.RequestUri?.AbsolutePath ?? "?");
                    throw Unavailable();
                }

            case HttpStatusCode.GatewayTimeout:
                LogToolingStatus(logger, (int)response.StatusCode);
                throw new AppException(ErrorCodes.AnsibleServiceTimeout, "The Ansible tooling service did not finish in time.");

            case HttpStatusCode.BadRequest:
                LogRejectedRequest(logger);
                throw new InvalidOperationException("The Ansible tooling service rejected a request that the API should have rejected itself.");

            default:
                LogToolingStatus(logger, (int)response.StatusCode);
                throw Unavailable();
        }
    }

    private static AppException Unavailable() =>
        new(ErrorCodes.AnsibleServiceUnavailable, "The Ansible tooling service is unavailable. Try again later.");

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ansible tooling service timed out.")]
    private static partial void LogTimeout(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ansible tooling service is unreachable.")]
    private static partial void LogUnreachable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ansible tooling service answered with status {StatusCode}.")]
    private static partial void LogToolingStatus(ILogger logger, int statusCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ansible tooling service rejected the request (400): the API sent input it should have validated.")]
    private static partial void LogRejectedRequest(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ansible tooling service returned an invalid response for {Endpoint}.")]
    private static partial void LogInvalidResponse(ILogger logger, string endpoint);
}
