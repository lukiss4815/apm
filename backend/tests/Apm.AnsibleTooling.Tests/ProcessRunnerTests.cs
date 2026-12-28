using System.Diagnostics;
using System.Globalization;
using System.Text;
using Apm.AnsibleTooling.Processes;

namespace Apm.AnsibleTooling.Tests;

/// <summary>Process execution rules of ansible-integration.md §7.2, with real processes (inside the tooling image).</summary>
public sealed class ProcessRunnerTests
{
    /// <summary>Any directory: these processes do not use it.</summary>
    private const string Home = "/tmp/apm-process-home";

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task A_process_over_the_timeout_is_killed_and_reported_as_timed_out()
    {
        var runner = new ProcessRunner(TimeSpan.FromSeconds(1));
        var stopwatch = Stopwatch.StartNew();

        var result = await runner.RunAsync("python3", ["-I", "-c", "import time; time.sleep(30)"], 1024, 1024, Home, TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    /// <summary>
    /// #16: a timeout kills the whole process tree. The command has a child and a grandchild shell, each with a
    /// <c>sleep</c> (unique fractional durations as markers). Their PIDs are recorded while they run; after the timeout
    /// none of them may exist in <c>/proc</c> – neither running nor as a zombie (a zombie's cmdline is empty, so the check
    /// is by PID). Passes with and without <c>docker run --init</c> (checked in B4); CI uses <c>--init</c> like compose.
    /// </summary>
    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task A_timeout_kills_the_whole_process_tree_and_leaves_no_process_or_zombie()
    {
        var ct = TestContext.Current.CancellationToken;
        var unique = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var childMarker = $"301.{unique}";
        var grandchildMarker = $"302.{unique}";
        var runner = new ProcessRunner(TimeSpan.FromSeconds(10));

        var run = runner.RunAsync(
            "sh", ["-c", $"sleep {childMarker} & sh -c 'sleep {grandchildMarker} & wait' & wait"], 1024, 1024, Home, ct);

        // The tree while it runs: sh → (sleep <child>, sh → sleep <grandchild>). The 10 s timeout leaves ample time to find
        // it on a slow runner; the search ends as soon as the tree is complete.
        int[] tree = [];
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            var sleeps = ProcFs.FindByCmdline(childMarker).Concat(ProcFs.FindByCmdline(grandchildMarker)).ToArray();
            if (sleeps.Length == 2)
            {
                tree = [.. sleeps, .. sleeps.Select(ProcFs.ParentOf).OfType<int>().Distinct()];
                break;
            }

            await Task.Delay(50, ct);
        }

        Assert.True(tree.Length == 4, $"expected 2 sleeps and their 2 parent shells, found PIDs [{string.Join(", ", tree)}]");
        Assert.All(tree, pid => Assert.True(ProcFs.Exists(pid)));

        var result = await run;
        Assert.True(result.TimedOut);

        // Give the kernel and the init process a moment to remove the killed processes.
        var remaining = tree;
        for (var i = 0; i < 40 && remaining.Length > 0; i++)
        {
            await Task.Delay(50, ct);
            remaining = [.. tree.Where(ProcFs.Exists)];
        }

        Assert.True(
            remaining.Length == 0,
            "processes of the killed tree remain: " + string.Join("; ", remaining.Select(p => $"{p} state {ProcFs.State(p)}")));
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task Output_over_the_cap_is_flagged_and_the_process_still_finishes()
    {
        var runner = new ProcessRunner(TimeSpan.FromSeconds(30));

        // 5 MB on stdout against the 4 MB cap of ansible-doc output.
        var result = await runner.RunAsync(
            "python3", ["-I", "-c", "import sys; sys.stdout.write('x' * (5 * 1024 * 1024))"], 4 * 1024 * 1024, 1024, Home,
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
            "python3", ["-I", "-c", "import sys, os; print(sys.argv[1]); print(os.environ['ANSIBLE_CONFIG'])", "$(id); `id` | x"], 1024, 1024, Home,
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.OutputLimitExceeded);
        Assert.Equal("$(id); `id` | x\n/etc/apm/ansible.cfg\n", result.StandardOutput);
    }

    /// <summary>
    /// #7: the process gets exactly the §7.2 environment plus PATH. A canary set in this process after startup, and the
    /// image's own variables (APM_ANSIBLE_TESTS, ASPNETCORE_TEST_CONTENTROOT_*, PIP_*, DOTNET_*), must not be inherited.
    /// </summary>
    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task The_process_environment_is_exactly_the_tool_environment_plus_path()
    {
        Environment.SetEnvironmentVariable("APM_LEAK_CANARY", "secret");
        try
        {
            Assert.Equal("1", Environment.GetEnvironmentVariable("APM_ANSIBLE_TESTS"));
            var runner = new ProcessRunner(TimeSpan.FromSeconds(30));

            var result = await runner.RunAsync("env", ["-0"], 64 * 1024, 1024, Home, TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
            var variables = result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(v => v.Split('=', 2))
                .ToDictionary(v => v[0], v => v[1], StringComparer.Ordinal);
            Assert.Equal(
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["ANSIBLE_CONFIG"] = "/etc/apm/ansible.cfg",
                    ["ANSIBLE_FORCE_COLOR"] = "0",
                    ["ANSIBLE_NOCOLOR"] = "1",
                    ["HOME"] = Home,
                    ["LANG"] = "C.UTF-8",
                    ["PATH"] = Environment.GetEnvironmentVariable("PATH")!,
                    ["PY_COLORS"] = "0",
                }.OrderBy(p => p.Key, StringComparer.Ordinal),
                variables.OrderBy(p => p.Key, StringComparer.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("APM_LEAK_CANARY", null);
        }
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task Combined_output_holds_stdout_and_stderr_and_runs_in_the_working_directory()
    {
        var runner = new ProcessRunner(TimeSpan.FromSeconds(30));
        var dir = Directory.CreateTempSubdirectory("apm-runner-").FullName;
        try
        {
            var result = await runner.RunCombinedAsync(
                "sh", ["-c", "pwd; echo err >&2; exit 4"], 1024, Home, dir, TestContext.Current.CancellationToken);

            Assert.Equal(4, result.ExitCode);
            Assert.Equal(string.Empty, result.StandardError);
            var lines = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal);
            Assert.Equal([dir, "err"], lines);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task Combined_output_over_the_cap_is_truncated_and_flagged()
    {
        var runner = new ProcessRunner(TimeSpan.FromSeconds(30));

        var result = await runner.RunCombinedAsync(
            "python3", ["-I", "-c", "import sys; sys.stdout.write('o' * 3000); sys.stdout.flush(); sys.stderr.write('e' * 3000)"], 4096, Home, "/tmp",
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.OutputLimitExceeded);
        Assert.Equal(4096, Encoding.UTF8.GetByteCount(result.StandardOutput));
    }

    /// <summary>Minimal <c>/proc</c> reader for the process-tree test (Linux only).</summary>
    private static class ProcFs
    {
        public static IEnumerable<int> FindByCmdline(string marker)
        {
            foreach (var dir in Directory.EnumerateDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(dir), out var pid))
                {
                    continue;
                }

                string cmdline;
                try
                {
                    cmdline = File.ReadAllText(Path.Combine(dir, "cmdline"));
                }
                catch (IOException)
                {
                    continue;
                }

                // The sleep itself (argv = sleep\0<marker>), not the shells whose script contains the marker.
                if (cmdline == $"sleep\0{marker}\0")
                {
                    yield return pid;
                }
            }
        }

        public static bool Exists(int pid) => Directory.Exists($"/proc/{pid}");

        public static int? ParentOf(int pid) => ReadStat(pid) is { } stat && int.TryParse(stat[3], out var ppid) ? ppid : null;

        public static string State(int pid) => ReadStat(pid)?[2] ?? "gone";

        /// <summary>Fields of <c>/proc/&lt;pid&gt;/stat</c>; the command name (field 2) may contain spaces, so split after its ')'.</summary>
        private static string[]? ReadStat(int pid)
        {
            try
            {
                var stat = File.ReadAllText($"/proc/{pid}/stat");
                var close = stat.LastIndexOf(')');
                return [.. stat[..stat.IndexOf('(')].Trim().Split(' ').Append(stat[(stat.IndexOf('(') + 1)..close]), .. stat[(close + 2)..].Split(' ')];
            }
            catch (IOException)
            {
                return null;
            }
        }
    }
}
