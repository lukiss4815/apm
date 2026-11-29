using System.Text.Json;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Modules.ImportModules;
using Apm.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Apm.Infrastructure.Modules;

/// <summary>
/// Reads <c>modules.json</c> from <c>Modules:ConfigPath</c> (default <c>config/modules.json</c>, relative paths against the
/// application directory, docker.md §6) on every import. The path is logged, never returned to clients.
/// </summary>
internal sealed partial class ModuleCatalogConfigSource(IConfiguration configuration, ILogger<ModuleCatalogConfigSource> logger)
    : IModuleCatalogConfigSource
{
    public const string ConfigPathKey = "Modules:ConfigPath";
    public const string DefaultConfigPath = "config/modules.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ModuleCatalogConfig> LoadAsync(CancellationToken cancellationToken)
    {
        var configured = configuration[ConfigPathKey];
        var path = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? DefaultConfigPath : configured, AppContext.BaseDirectory);

        try
        {
            await using var stream = File.OpenRead(path);
            var config = await JsonSerializer.DeserializeAsync<ModuleCatalogConfig>(stream, JsonOptions, cancellationToken);
            return config ?? throw Failed("The module catalog configuration is empty.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            LogMissing(logger, path);
            throw Failed("The module catalog configuration was not found.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogUnreadable(logger, path, ex);
            throw Failed("The module catalog configuration could not be read.");
        }
        catch (JsonException ex)
        {
            LogUnparsable(logger, path, ex.LineNumber, ex.BytePositionInLine);
            throw Failed("The module catalog configuration is not valid JSON or has values of the wrong type.");
        }
    }

    private static AppException Failed(string detail) => new(ErrorCodes.ModuleImportFailed, detail);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Module catalog configuration not found at {Path}.")]
    private static partial void LogMissing(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Module catalog configuration at {Path} could not be read.")]
    private static partial void LogUnreadable(ILogger logger, string path, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Module catalog configuration at {Path} is not valid (line {Line}, byte {Position}).")]
    private static partial void LogUnparsable(ILogger logger, string path, long? line, long? position);
}
