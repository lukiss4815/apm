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

    public static async Task<AnsibleVersions> ReadAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        BufferedCommandResult result;
        try
        {
            result = await Cli.Wrap("python3")
                .WithArguments(["-I", "-c", Script])
                .WithEnvironmentVariables(ToolProcessEnvironment.Variables)
                .WithValidation(CommandResultValidation.None)
                .ExecuteBufferedAsync(cts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException($"Ansible version probe timed out after {timeout.TotalSeconds:0} s.");
        }

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Ansible version probe exited with code {result.ExitCode}: {Truncate(result.StandardError)}");
        }

        return Parse(result.StandardOutput);
    }

    internal static AnsibleVersions Parse(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            var core = document.RootElement.GetProperty("core").GetString();
            var lint = document.RootElement.GetProperty("lint").GetString();
            if (string.IsNullOrWhiteSpace(core) || string.IsNullOrWhiteSpace(lint))
            {
                throw new InvalidOperationException("Ansible version probe returned an empty version.");
            }

            return new AnsibleVersions(core, lint);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException)
        {
            throw new InvalidOperationException($"Ansible version probe returned invalid output: {Truncate(output)}", ex);
        }
    }

    private static string Truncate(string text) =>
        text.Length <= MaxDiagnosticLength ? text.Trim() : text[..MaxDiagnosticLength].Trim() + "…";
}
