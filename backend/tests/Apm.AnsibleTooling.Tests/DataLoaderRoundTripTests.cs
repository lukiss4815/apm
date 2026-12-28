using System.Text.Json;
using Apm.AnsibleTooling.Processes;

namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// #27 (ansible-integration.md §5.2): generated playbooks, loaded by Ansible's DataLoader in the tooling image, equal the
/// generator input – strictly by type and value – keep every user string untrusted (!unsafe) and run no lookup. The
/// fixtures under <c>backend/tests/Fixtures/generated/</c> are the real generator output, kept in sync by
/// <c>Apm.Infrastructure.Tests</c> <c>GeneratedFixturesTests</c>; their <c>expected.json</c> was written from the C# input.
/// </summary>
public sealed class DataLoaderRoundTripTests
{
    private const string MarkerPrefix = "/tmp/apm-rt-";

    private static string FixtureDirectory => Path.Combine(AppContext.BaseDirectory, "Fixtures", "generated");

    /// <summary>The cases of GeneratedFixturesTests (the fixture directory holds exactly these, checked there).</summary>
    public static TheoryData<string> Cases => ["lookups", "numbers", "text", "yaml11-strings"];

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public void Every_fixture_case_is_tested()
    {
        var onDisk = Directory.GetFiles(FixtureDirectory, "*.yml").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal);

        Assert.Equal(Cases.Select(c => (string)c.Data).Order(StringComparer.Ordinal), onDisk);
    }

    [Theory(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    [MemberData(nameof(Cases))]
    public async Task Generated_playbook_loads_as_its_input(string name)
    {
        var (ok, problems) = await RunRoundTrip(Path.Combine(FixtureDirectory, name + ".yml"), Path.Combine(FixtureDirectory, name + ".expected.json"));

        Assert.True(ok, $"{name}: {problems.Count} problem(s):\n" + string.Join("\n", problems));
        Assert.Empty(Directory.GetFiles("/tmp", "apm-rt-*"));
    }

    /// <summary>
    /// Self-test of the comparison (not a fixture case): dict keys written unquoted load as int / float and must be
    /// reported, although str(1) == "1".
    /// </summary>
    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task The_comparison_reports_dict_keys_that_load_as_numbers()
    {
        var dir = Directory.CreateTempSubdirectory("apm-roundtrip-self-test-").FullName;
        try
        {
            var yml = Path.Combine(dir, "keys.yml");
            var expected = Path.Combine(dir, "keys.expected.json");
            await File.WriteAllTextAsync(
                yml,
                "---\n- name: !unsafe \"Keys\"\n  hosts: web\n  become: true\n  gather_facts: true\n  tasks:\n" +
                "    - name: !unsafe \"Dict\"\n      ansible.builtin.debug:\n        msg:\n          1: !unsafe \"a\"\n          1.5: !unsafe \"b\"\n",
                TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(
                expected,
                """{"playbook": [{"name": "Keys", "hosts": "web", "become": true, "gather_facts": true, "tasks": [{"name": "Dict", "ansible.builtin.debug": {"msg": {"1": "a", "1.5": "b"}}}]}], "trustedPaths": ["/0/hosts"]}""",
                TestContext.Current.CancellationToken);

            var (ok, problems) = await RunRoundTrip(yml, expected);

            Assert.False(ok);
            Assert.Equal(
                ["/0/tasks/0/ansible.builtin.debug/msg: key 1 loaded as number, expected str",
                 "/0/tasks/0/ansible.builtin.debug/msg: key 1.5 loaded as number, expected str"],
                problems);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static async Task<(bool Ok, List<string?> Problems)> RunRoundTrip(string yml, string expected)
    {
        var runner = new ProcessRunner(TimeSpan.FromSeconds(60));

        var result = await runner.RunAsync(
            "python3",
            ["-I", Path.Combine(AppContext.BaseDirectory, "Scripts", "roundtrip.py"), yml, expected, MarkerPrefix],
            1024 * 1024,
            1024 * 1024,
            Path.GetTempPath(),
            TestContext.Current.CancellationToken);

        // A crash of the loader (e.g. a YAML error) is a failure with Ansible's message.
        Assert.True(result.ExitCode == 0, $"roundtrip.py exited with {result.ExitCode}:\n{result.StandardError}");
        using var verdict = JsonDocument.Parse(result.StandardOutput);
        return (
            verdict.RootElement.GetProperty("ok").GetBoolean(),
            [.. verdict.RootElement.GetProperty("problems").EnumerateArray().Select(p => p.GetString())]);
    }
}
