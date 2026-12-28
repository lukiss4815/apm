using System.Text.Json.Nodes;
using Apm.AnsibleTooling.Processes;

namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// D-17: the committed fixture <c>backend/tests/Fixtures/yaml11-unsafe-resolution.json</c> (how Ansible's DataLoader
/// reads each value tagged <c>!unsafe</c>, per style) must equal what the installed Ansible produces now. It fails after
/// an Ansible upgrade that changes the resolution; regenerate as described in backend/tests/Fixtures/README.md, then
/// <c>Apm.Infrastructure.Tests</c> checks the generator's classifier against the new file.
/// </summary>
public sealed class Yaml11ResolutionFixtureTests
{
    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task The_committed_resolution_fixture_equals_the_live_ansible_resolution()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "yaml11-unsafe-resolution.json");
        var runner = new ProcessRunner(TimeSpan.FromSeconds(120));

        var result = await runner.RunAsync(
            "python3",
            ["-I", Path.Combine(AppContext.BaseDirectory, "Scripts", "capture_yaml11_resolution.py"), fixturePath],
            1024 * 1024,
            64 * 1024,
            Path.GetTempPath(),
            TestContext.Current.CancellationToken);

        Assert.True(result.ExitCode == 0, $"capture_yaml11_resolution.py exited with {result.ExitCode}:\n{result.StandardError}");
        var committed = await File.ReadAllTextAsync(fixturePath, TestContext.Current.CancellationToken);
        if (committed != result.StandardOutput)
        {
            Assert.Fail(
                "The resolution fixture differs from the live Ansible output (regenerate: backend/tests/Fixtures/README.md). " +
                "Differing entries:\n" + Differences(committed, result.StandardOutput));
        }
    }

    /// <summary>The changed entries (by value), or a note that only the header or formatting differs.</summary>
    private static string Differences(string committed, string live)
    {
        var before = JsonNode.Parse(committed)!.AsObject();
        var after = JsonNode.Parse(live)!.AsObject();
        var lines = new List<string>();
        if (before["ansibleCore"]?.ToJsonString() != after["ansibleCore"]?.ToJsonString())
        {
            lines.Add($"ansibleCore: {before["ansibleCore"]} -> {after["ansibleCore"]}");
        }

        var old = before["values"]!.AsArray().ToDictionary(v => v!["value"]!.GetValue<string>(), v => v!["results"]!.ToJsonString());
        foreach (var entry in after["values"]!.AsArray())
        {
            var value = entry!["value"]!.GetValue<string>();
            var results = entry["results"]!.ToJsonString();
            if (!old.TryGetValue(value, out var previous) || previous != results)
            {
                lines.Add($"{entry["value"]!.ToJsonString()}: {previous ?? "(new)"} -> {results}");
            }
        }

        return lines.Count > 0 ? string.Join("\n", lines) : "(only the header or formatting differs)";
    }
}
