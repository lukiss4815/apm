using Apm.AnsibleTooling.Processes;
using Apm.AnsibleTooling.Validation;

namespace Apm.AnsibleTooling.ModuleDocs;

/// <summary>Seam for running ansible-doc (tests count process starts through it).</summary>
public interface IAnsibleDocRunner
{
    Task<ProcessResult> RunAsync(IReadOnlyList<string> fqcns, CancellationToken cancellationToken);
}

/// <summary>
/// Runs <c>ansible-doc -j -t module &lt;fqcn…&gt;</c> (ansible-integration.md §3.3, §7.2) with a <c>HOME</c> of its own.
/// </summary>
internal sealed class AnsibleDocRunner(ProcessRunner runner, ValidationSettings settings, ILogger<AnsibleDocRunner> logger) : IAnsibleDocRunner
{
    /// <summary>Hard cap for stdout: exceeding it is a tool failure, never a partial parse (§7.2).</summary>
    public const int MaxStandardOutputBytes = 4 * 1024 * 1024;

    /// <summary>stderr only carries warnings (e.g. "… was not found"); it is logged at Debug level.</summary>
    public const int MaxStandardErrorBytes = 64 * 1024;

    public const string Executable = "ansible-doc";

    public async Task<ProcessResult> RunAsync(IReadOnlyList<string> fqcns, CancellationToken cancellationToken)
    {
        using var work = WorkDirectory.Create(settings.WorkRoot, logger);
        return await runner.RunAsync(
            Executable, BuildArguments(fqcns), MaxStandardOutputBytes, MaxStandardErrorBytes, WorkDirectory.HomeOf(work.Path), cancellationToken);
    }

    /// <summary>
    /// The argument list given to CliWrap (<c>WithArguments(string[])</c>, no shell): <c>-j -t module</c>, then one element
    /// per FQCN. The FQCNs were validated against the FQCN regex before this point, so none can start with a dash or
    /// contain spaces or shell characters.
    /// </summary>
    internal static string[] BuildArguments(IReadOnlyList<string> fqcns) => ["-j", "-t", "module", .. fqcns];
}
