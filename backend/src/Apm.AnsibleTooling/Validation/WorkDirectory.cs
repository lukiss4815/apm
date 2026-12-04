using System.Text;

namespace Apm.AnsibleTooling.Validation;

/// <summary>
/// The per-request directory <c>&lt;WorkRoot&gt;/&lt;guid&gt;/</c> (a tmpfs in the container, ansible-integration.md §7.2)
/// with <c>playbook.yml</c>, <c>inventory.ini</c> (the target groups as empty sections) and <c>.ansible-lint</c>.
/// Disposing deletes it with everything the tools wrote into it.
/// </summary>
public sealed partial class WorkDirectory : IDisposable
{
    public const string PlaybookFileName = "playbook.yml";
    public const string InventoryFileName = "inventory.ini";
    public const string LintConfigFileName = ".ansible-lint";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ILogger _logger;

    private WorkDirectory(string path, ILogger logger)
    {
        Path = path;
        _logger = logger;
    }

    /// <summary>Absolute path of the directory (no trailing separator).</summary>
    public string Path { get; }

    public static async Task<WorkDirectory> CreateAsync(
        string workRoot,
        string yaml,
        IReadOnlyList<string> groups,
        string lintConfigPath,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var path = System.IO.Path.Combine(workRoot, Guid.NewGuid().ToString("D"));
        Directory.CreateDirectory(path);
        var directory = new WorkDirectory(path, logger);
        try
        {
            await File.WriteAllTextAsync(System.IO.Path.Combine(path, PlaybookFileName), yaml, Utf8NoBom, cancellationToken);
            await File.WriteAllTextAsync(System.IO.Path.Combine(path, InventoryFileName), BuildInventory(groups), Utf8NoBom, cancellationToken);
            File.Copy(lintConfigPath, System.IO.Path.Combine(path, LintConfigFileName));
            return directory;
        }
        catch
        {
            directory.Dispose();
            throw;
        }
    }

    /// <summary>One empty section per group (<c>[web]</c>), LF line endings. The names were validated before.</summary>
    internal static string BuildInventory(IReadOnlyList<string> groups) =>
        string.Concat(groups.Distinct(StringComparer.Ordinal).Select(g => $"[{g}]\n"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never hides the request's own result; the tmpfs is bounded and an operator sees the warning.
            LogDeleteFailed(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete a validation work directory.")]
    private static partial void LogDeleteFailed(ILogger logger, Exception exception);
}
