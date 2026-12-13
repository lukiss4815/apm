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
/// <c>ansible_service_unavailable</c>; 504 and the client's own timeout → <c>ansible_service_timeout</c>; 400 and 413 mean
/// the API sent something it should have rejected itself → logged as an error and surfaced as 500 <c>internal_error</c>.
/// A 200 body that is not a consistent result is a tool failure (<c>ansible_service_unavailable</c>, error log).
/// </summary>
public sealed partial class AnsibleToolingClient(HttpClient http, ILogger<AnsibleToolingClient> logger) : IAnsibleTooling
{
    /// <summary>Name of the <see cref="HttpClient"/> registration (tests replace its primary handler).</summary>
    public const string HttpClientName = "AnsibleTooling";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The request of <c>/v1/validate</c>: YAML of the level-1 limit (1 MiB) must fit the tooling's 4 MiB body limit
    /// (ansible-integration.md §7.1). The default encoder escapes HTML-sensitive ASCII (<c>&lt;</c>, <c>&amp;</c>, <c>'</c>,
    /// <c>+</c>, …) as 6-byte <c>\u00XX</c> – up to 6× the YAML. The relaxed encoder writes them and every other BMP
    /// character literally; the worst case left is a character outside the BMP (4 UTF-8 bytes → a 12-byte escaped pair,
    /// 3×). Safe here: service-to-service JSON, never embedded in HTML or script.
    /// </summary>
    private static readonly JsonSerializerOptions ValidateRequestOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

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

    public async Task<ToolValidation> ValidateAsync(string yaml, IReadOnlyList<string> groups, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () => http.PostAsJsonAsync("v1/validate", new ValidateRequest(yaml, groups), ValidateRequestOptions, cancellationToken),
            cancellationToken);

        var body = await ReadAsync<ValidateResponse>(response, cancellationToken);
        if (ToValidation(body) is { } validation)
        {
            return validation;
        }

        LogInvalidResponse(logger, "validate");
        throw Unavailable();
    }

    /// <summary>
    /// Maximum length of a stored <c>output</c> (<c>validation_runs_output_len</c>: 262 144 characters). The tooling truncates
    /// to 256 KB; a longer output is an inconsistent response.
    /// </summary>
    public const int MaxOutputLength = 262_144;

    /// <summary>
    /// The response as an Application result, or <c>null</c> when it is inconsistent (§7.1, §6): a missing field, lint
    /// present after a failed syntax-check or missing after a passed one, a timed-out run in a 200, a duration outside
    /// <c>0..int.MaxValue</c>, an output over the stored limit, an issue without rule or message.
    /// </summary>
    internal static ToolValidation? ToValidation(ValidateResponse? body)
    {
        if (body is null || string.IsNullOrWhiteSpace(body.AnsibleCore) || string.IsNullOrWhiteSpace(body.AnsibleLint))
        {
            return null;
        }

        var syntaxCheck = ToRun(body.SyntaxCheck);
        if (syntaxCheck is null || (body.Lint is null) == syntaxCheck.Success)
        {
            return null;
        }

        ToolRunResult? lint = null;
        if (body.Lint is not null && (lint = ToRun(body.Lint)) is null)
        {
            return null;
        }

        return new ToolValidation(body.AnsibleCore, body.AnsibleLint, syntaxCheck, lint);
    }

    private static ToolRunResult? ToRun(ToolResult? run)
    {
        if (run is null || run.TimedOut || run.DurationMs is < 0 or > int.MaxValue || run.Output is null
            || run.Output.Length > MaxOutputLength || run.Issues is null)
        {
            return null;
        }

        var issues = new List<ToolFinding>(run.Issues.Count);
        foreach (var issue in run.Issues)
        {
            if (issue is null || string.IsNullOrEmpty(issue.Rule) || issue.Message is null || string.IsNullOrEmpty(issue.Level))
            {
                return null;
            }

            issues.Add(new ToolFinding(issue.Line, issue.Column, Clean(issue.Rule), Clean(issue.Message), issue.Level));
        }

        return new ToolRunResult(run.Success, (int)run.DurationMs, Clean(run.Output), issues);
    }

    /// <summary>PostgreSQL text and jsonb cannot store NUL; tool text is untrusted, so NUL becomes U+FFFD.</summary>
    private static string Clean(string text) => text.Contains('\0', StringComparison.Ordinal) ? text.Replace('\0', '\uFFFD') : text;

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
            case HttpStatusCode.RequestEntityTooLarge:
                // ansible-integration.md §7.1: a tooling 400/413 is a bug of the API (it limits the YAML itself).
                LogRejectedRequest(logger, (int)response.StatusCode);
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Ansible tooling service rejected the request ({StatusCode}): the API sent input it should have validated.")]
    private static partial void LogRejectedRequest(ILogger logger, int statusCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ansible tooling service returned an invalid response for {Endpoint}.")]
    private static partial void LogInvalidResponse(ILogger logger, string endpoint);
}
