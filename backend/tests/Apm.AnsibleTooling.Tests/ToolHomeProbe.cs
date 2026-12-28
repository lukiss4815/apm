namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// Reads from <c>/proc</c> which <c>HOME</c> the real tool processes below a work root get while a request runs (Linux only).
/// </summary>
internal static class ToolHomeProbe
{
    /// <summary>One observation: the executable script of the process and its <c>HOME</c>, which existed at that moment.</summary>
    public sealed record Sample(string Tool, string Home, bool Exists);

    /// <summary>Samples until <paramref name="requests"/> finished; each inner list is what ran at the same moment.</summary>
    public static async Task<List<List<Sample>>> WatchAsync(string workRoot, Task requests, CancellationToken cancellationToken)
    {
        var moments = new List<List<Sample>>();
        while (!requests.IsCompleted)
        {
            var now = Snapshot(workRoot);
            if (now.Count > 0)
            {
                moments.Add(now);
            }

            await Task.Delay(10, cancellationToken);
        }

        return moments;
    }

    private static List<Sample> Snapshot(string workRoot)
    {
        var samples = new List<Sample>();
        foreach (var process in Directory.EnumerateDirectories("/proc").Where(d => int.TryParse(Path.GetFileName(d), out _)))
        {
            try
            {
                // "python3 /usr/local/bin/ansible-lint -f sarif …": the script is the second argument.
                var tool = File.ReadAllText(Path.Combine(process, "cmdline")).Split('\0').Take(2)
                    .Select(Path.GetFileName).FirstOrDefault(a => a is "ansible-playbook" or "ansible-lint" or "ansible-doc");
                var home = File.ReadAllText(Path.Combine(process, "environ")).Split('\0')
                    .FirstOrDefault(v => v.StartsWith("HOME=", StringComparison.Ordinal))?["HOME=".Length..];

                // Other test classes run tools at the same time, with other work roots.
                if (tool is not null && home?.StartsWith(workRoot + "/", StringComparison.Ordinal) == true)
                {
                    samples.Add(new Sample(tool, home, Directory.Exists(home)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The process ended meanwhile.
            }
        }

        return samples;
    }
}
