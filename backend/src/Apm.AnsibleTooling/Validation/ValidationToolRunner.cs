using Apm.AnsibleTooling.Processes;

namespace Apm.AnsibleTooling.Validation;

/// <summary>Seam for running the two validation tools in a work directory (tests replace it to count and fake runs).</summary>
public interface IValidationToolRunner
{
    /// <summary>syntax-check: stdout and stderr together in <see cref="ProcessResult.StandardOutput"/>.</summary>
    Task<ProcessResult> SyntaxCheckAsync(string workDirectory, CancellationToken cancellationToken);

    /// <summary>ansible-lint: SARIF on stdout, stderr separately (only logged).</summary>
    Task<ProcessResult> LintAsync(string workDirectory, CancellationToken cancellationToken);
}

/// <summary>Runs syntax-check and ansible-lint with the rules of ansible-integration.md §6.1, §6.2 and §7.2.</summary>
internal sealed class ValidationToolRunner(ProcessRunner runner) : IValidationToolRunner
{
    /// <summary>syntax-check stdout+stderr: beyond the cap the output is truncated (not a failure).</summary>
    public const int MaxSyntaxCheckOutputBytes = 4 * 1024 * 1024;

    /// <summary>ansible-lint stdout (SARIF): exceeding the cap is a tool failure, never a partial parse.</summary>
    public const int MaxLintStandardOutputBytes = 4 * 1024 * 1024;

    /// <summary>ansible-lint stderr is noise (warnings, deprecations, tracebacks – #26): only logged at Debug level.</summary>
    public const int MaxLintStandardErrorBytes = 64 * 1024;

    public const string SyntaxCheckExecutable = "ansible-playbook";
    public const string LintExecutable = "ansible-lint";

    /// <summary>Relative paths: the process runs in the work directory.</summary>
    internal static readonly string[] SyntaxCheckArguments =
        ["--syntax-check", "-i", WorkDirectory.InventoryFileName, WorkDirectory.PlaybookFileName];

    /// <summary>The <c>.ansible-lint</c> configuration is found in the working directory.</summary>
    internal static readonly string[] LintArguments = ["-f", "sarif", "--nocolor", WorkDirectory.PlaybookFileName];

    public Task<ProcessResult> SyntaxCheckAsync(string workDirectory, CancellationToken cancellationToken) =>
        runner.RunCombinedAsync(SyntaxCheckExecutable, SyntaxCheckArguments, MaxSyntaxCheckOutputBytes, WorkDirectory.HomeOf(workDirectory), workDirectory, cancellationToken);

    public Task<ProcessResult> LintAsync(string workDirectory, CancellationToken cancellationToken) =>
        runner.RunAsync(
            LintExecutable,
            LintArguments,
            MaxLintStandardOutputBytes,
            MaxLintStandardErrorBytes,
            WorkDirectory.HomeOf(workDirectory),
            cancellationToken,
            workDirectory);
}
