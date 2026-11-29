using System.Diagnostics;
using CliWrap;

namespace Apm.AnsibleTooling.Processes;

/// <summary>Outcome of one tool process. When <see cref="TimedOut"/> is set the process was killed and the output is unusable.</summary>
public sealed record ProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    bool OutputLimitExceeded,
    TimeSpan Duration);

/// <summary>
/// Runs tool processes with the rules of ansible-integration.md §7.2: an argument list (never a shell), the fixed tool
/// environment, no exit-code validation (callers interpret exit codes), a per-process timeout that kills the process, and
/// capped stdout/stderr buffers.
/// </summary>
public sealed class ProcessRunner(TimeSpan timeout)
{
    public TimeSpan Timeout { get; } = timeout;

    public async Task<ProcessResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        int standardOutputLimitBytes,
        int standardErrorLimitBytes,
        CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(Timeout);

        var stdout = new CappedOutputBuffer(standardOutputLimitBytes);
        var stderr = new CappedOutputBuffer(standardErrorLimitBytes);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var result = await Cli.Wrap(executable)
                .WithArguments(arguments)
                .WithEnvironmentVariables(ToolProcessEnvironment.Variables)
                .WithValidation(CommandResultValidation.None)
                .WithStandardOutputPipe(stdout.Target)
                .WithStandardErrorPipe(stderr.Target)
                .ExecuteAsync(cts.Token);

            return new ProcessResult(result.ExitCode, stdout.GetText(), stderr.GetText(), false, stdout.LimitExceeded, result.RunTime);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Our timeout fired (not the caller's token): CliWrap has killed the process.
            return new ProcessResult(-1, string.Empty, stderr.GetText(), true, stdout.LimitExceeded, stopwatch.Elapsed);
        }
    }
}
