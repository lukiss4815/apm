using System.Diagnostics;
using Apm.AnsibleTooling.Processes;

namespace Apm.AnsibleTooling.Tests;

/// <summary>Process execution rules of ansible-integration.md §7.2, with real processes (inside the tooling image).</summary>
public sealed class ProcessRunnerTests
{
    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task A_process_over_the_timeout_is_killed_and_reported_as_timed_out()
    {
        var runner = new ProcessRunner(TimeSpan.FromSeconds(1));
        var stopwatch = Stopwatch.StartNew();

        var result = await runner.RunAsync("python3", ["-I", "-c", "import time; time.sleep(30)"], 1024, 1024, TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task Output_over_the_cap_is_flagged_and_the_process_still_finishes()
    {
        var runner = new ProcessRunner(TimeSpan.FromSeconds(30));

        // 5 MB on stdout against the 4 MB cap of ansible-doc output.
        var result = await runner.RunAsync(
            "python3", ["-I", "-c", "import sys; sys.stdout.write('x' * (5 * 1024 * 1024))"], 4 * 1024 * 1024, 1024,
            TestContext.Current.CancellationToken);

        Assert.False(result.TimedOut);
        Assert.Equal(0, result.ExitCode);
        Assert.True(result.OutputLimitExceeded);
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task Arguments_are_passed_as_a_list_never_through_a_shell()
    {
        var runner = new ProcessRunner(TimeSpan.FromSeconds(30));

        var result = await runner.RunAsync(
            "python3", ["-I", "-c", "import sys, os; print(sys.argv[1]); print(os.environ['ANSIBLE_CONFIG'])", "$(id); `id` | x"], 1024, 1024,
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.OutputLimitExceeded);
        Assert.Equal("$(id); `id` | x\n/etc/apm/ansible.cfg\n", result.StandardOutput);
    }
}
