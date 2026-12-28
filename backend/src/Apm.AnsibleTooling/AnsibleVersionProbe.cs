using System.Text.Json;
using CliWrap;
using CliWrap.Buffered;

namespace Apm.AnsibleTooling;

/// <summary>Installed ansible-core and ansible-lint versions, read once at startup.</summary>
public sealed record AnsibleVersions(string AnsibleCore, string AnsibleLint);

/// <summary>
/// Reads the installed versions from the Python distribution metadata (ansible-integration.md §7.1).
/// No network access is needed (unlike <c>ansible-lint --version</c>). Fails fast: any problem throws,
/// so the service never reports guessed or hard-coded versions.
/// </summary>
public static class AnsibleVersionProbe
{
    private const string Script =
        "import importlib.metadata as m, json; " +
        "print(json.dumps({'core': m.version('ansible-core'), 'lint': m.version('ansible-lint')}))";

    private const int MaxDiagnosticLength = 1024;

    public static Task<AnsibleVersions> ReadAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
        => ReadAsync("python3", ["-I", "-c", Script], timeout, cancellationToken);

    /// <summary>The probe with any command (tests use it to prove the fail-fast paths).</summary>
    internal static async Task<AnsibleVersions> ReadAsync(
        string executable,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        BufferedCommandResult result;
        try
        {
            result = await Cli.Wrap(executable)
                .WithArguments(arguments)
                .WithEnvironmentVariables(ToolProcessEnvironment.Build(ToolProcessEnvironment.NoHome))
                .WithValidation(CommandResultValidation.None)
                .ExecuteBufferedAsync(cts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException($"Ansible version probe timed out after {timeout.TotalSeconds:0} s.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // The executable does not exist or cannot be started.
            throw new InvalidOperationException($"Ansible version probe could not start '{executable}': {ex.Message}", ex);
        }

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Ansible version probe exited with code {result.ExitCode}: {Truncate(result.StandardError)}");
        }

        return Parse(result.StandardOutput);
    }

    /// <summary>
    /// Parses <c>{"core": "…", "lint": "…"}</c>. Any other shape – not JSON, not an object, a missing, non-string or
    /// blank version – throws, and the message always contains the (truncated) output, so an operator sees what Python printed.
    /// </summary>
    internal static AnsibleVersions Parse(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && TryGetVersion(root, "core", out var core)
                && TryGetVersion(root, "lint", out var lint))
            {
                return new AnsibleVersions(core, lint);
            }
        }
        catch (JsonException)
        {
            // Not JSON: reported below like every other unexpected output.
        }

        throw new InvalidOperationException($"Ansible version probe returned invalid output: {Truncate(output)}");
    }

    private static bool TryGetVersion(JsonElement root, string name, out string version)
    {
        version = string.Empty;
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        version = value.GetString()!;
        return !string.IsNullOrWhiteSpace(version);
    }

    private static string Truncate(string text) =>
        text.Length <= MaxDiagnosticLength ? text.Trim() : text[..MaxDiagnosticLength].Trim() + "…";
}
