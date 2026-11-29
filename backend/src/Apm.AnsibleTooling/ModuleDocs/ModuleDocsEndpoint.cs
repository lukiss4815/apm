using System.Text.Json;
using Apm.AnsibleTooling.Contracts;

namespace Apm.AnsibleTooling.ModuleDocs;

/// <summary><c>POST /v1/module-docs</c> (ansible-integration.md §3.3 step 2, §7.1–7.2).</summary>
public static partial class ModuleDocsEndpoint
{
    public static async Task<IResult> HandleAsync(
        ModuleDocsRequest? request,
        IAnsibleDocRunner runner,
        AnsibleVersions versions,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(ModuleDocsEndpoint));
        var modules = request?.Modules;
        var errors = ModuleDocsRequestValidator.Validate(modules);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors, title: "The request is invalid.");
        }

        var result = await runner.RunAsync(modules!, cancellationToken);

        if (!string.IsNullOrWhiteSpace(result.StandardError))
        {
            LogStandardError(logger, result.StandardError);
        }

        if (result.TimedOut)
        {
            LogTimedOut(logger, result.Duration.TotalMilliseconds);
            return Results.Problem(statusCode: StatusCodes.Status504GatewayTimeout, title: "ansible-doc timed out.");
        }

        if (result.OutputLimitExceeded)
        {
            LogOutputLimit(logger, AnsibleDocRunner.MaxStandardOutputBytes);
            return ToolFailure("ansible-doc output exceeded the size limit.");
        }

        if (result.ExitCode != 0)
        {
            LogExitCode(logger, result.ExitCode);
            return ToolFailure("ansible-doc failed.");
        }

        if (!TryParse(result.StandardOutput, modules!, out var docs, out var missing))
        {
            LogUnparsable(logger);
            return ToolFailure("ansible-doc returned output that could not be parsed.");
        }

        return Results.Ok(new ModuleDocsResponse(versions.AnsibleCore, docs, missing));
    }

    /// <summary>
    /// Top-level object keyed by FQCN; each value has a <c>doc</c> object (its siblings <c>examples</c>, <c>metadata</c>,
    /// <c>return</c> are dropped). A requested FQCN without a key is missing (ansible-doc only warns on stderr and exits 0).
    /// </summary>
    internal static bool TryParse(
        string output,
        IReadOnlyList<string> requested,
        out Dictionary<string, JsonElement> docs,
        out List<string> missing)
    {
        docs = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        missing = [];
        try
        {
            using var document = JsonDocument.Parse(output);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var fqcn in requested)
            {
                if (!document.RootElement.TryGetProperty(fqcn, out var entry))
                {
                    missing.Add(fqcn);
                    continue;
                }

                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("doc", out var doc)
                    || doc.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                docs[fqcn] = doc.Clone();
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static IResult ToolFailure(string title) =>
        Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: title);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ansible-doc stderr: {StandardError}")]
    private static partial void LogStandardError(ILogger logger, string standardError);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ansible-doc timed out after {DurationMs} ms and was killed.")]
    private static partial void LogTimedOut(ILogger logger, double durationMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "ansible-doc stdout exceeded {LimitBytes} bytes.")]
    private static partial void LogOutputLimit(ILogger logger, int limitBytes);

    [LoggerMessage(Level = LogLevel.Error, Message = "ansible-doc exited with code {ExitCode}.")]
    private static partial void LogExitCode(ILogger logger, int exitCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "ansible-doc output is not the expected JSON.")]
    private static partial void LogUnparsable(ILogger logger);
}
