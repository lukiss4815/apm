using System.Diagnostics;
using CliWrap;

namespace Apm.AnsibleTooling.Processes;

/// <summary>
/// Outcome of one tool process. When <see cref="TimedOut"/> is set the process tree was killed and the output is
/// unusable (empty). For a combined run (<see cref="ProcessRunner.RunCombinedAsync"/>) <see cref="StandardOutput"/>
/// holds stdout and stderr together and <see cref="StandardError"/> is empty.
/// </summary>
public sealed record ProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    bool OutputLimitExceeded,
    TimeSpan Duration);

/// <summary>
/// Runs tool processes with the rules of ansible-integration.md §7.2: an argument list (never a shell), exactly the tool
/// environment (<see cref="ToolProcessEnvironment.Build"/>, nothing inherited), no exit-code validation (callers
/// interpret exit codes), a per-process timeout that kills the whole process tree, and capped output buffers. Every caller
/// names the <c>HOME</c> of the process – a directory of its own request.
/// </summary>
public sealed class ProcessRunner(TimeSpan timeout)
{
    public TimeSpan Timeout { get; } = timeout;

    /// <summary>stdout and stderr captured separately, each with its own cap.</summary>
    public Task<ProcessResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        int standardOutputLimitBytes,
        int standardErrorLimitBytes,
        string home,
        CancellationToken cancellationToken,
        string? workingDirectory = null)
    {
        var stdout = new CappedOutputBuffer(standardOutputLimitBytes);
        var stderr = new CappedOutputBuffer(standardErrorLimitBytes);
        return RunCoreAsync(executable, arguments, home, workingDirectory, stdout, stderr, cancellationToken);
    }

    /// <summary>stdout and stderr captured together into one buffer (syntax-check, §7.2).</summary>
    public Task<ProcessResult> RunCombinedAsync(
        string executable,
        IReadOnlyList<string> arguments,
        int outputLimitBytes,
        string home,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        var output = new CappedOutputBuffer(outputLimitBytes);
        return RunCoreAsync(executable, arguments, home, workingDirectory, output, null, cancellationToken);
    }

    private async Task<ProcessResult> RunCoreAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string home,
        string? workingDirectory,
        CappedOutputBuffer stdout,
        CappedOutputBuffer? stderr,
        CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(Timeout);
        var stopwatch = Stopwatch.StartNew();

        var command = Cli.Wrap(executable)
            .WithArguments(arguments)
            .WithEnvironmentVariables(ToolProcessEnvironment.Build(home))
            .WithValidation(CommandResultValidation.None)
            .WithStandardOutputPipe(stdout.Target)
            .WithStandardErrorPipe((stderr ?? stdout).Target);
        if (workingDirectory is not null)
        {
            command = command.WithWorkingDirectory(workingDirectory);
        }

        try
        {
            // Cancelling the token makes CliWrap kill the process with its whole tree (#16; checked by a test).
            var result = await command.ExecuteAsync(cts.Token);

            return new ProcessResult(
                result.ExitCode, stdout.GetText(), stderr?.GetText() ?? string.Empty, false, stdout.LimitExceeded, result.RunTime);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Our timeout fired (not the caller's token).
            return new ProcessResult(-1, string.Empty, stderr?.GetText() ?? string.Empty, true, stdout.LimitExceeded, stopwatch.Elapsed);
        }
    }
}
