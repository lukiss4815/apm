using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Apm.Application.Interfaces;
using Apm.Infrastructure.Tests.Database;
using Apm.Infrastructure.Yaml;

namespace Apm.Infrastructure.Tests.Yaml;

/// <summary>Golden test of ansible-integration.md §5.7 and the line map of §5.6 (B3a criteria 1 and 4).</summary>
public sealed class GoldenPlaybookTests
{
    private static string Examples => Path.Combine(RepositoryPaths.Root, "agent-docs", "reference", "examples");

    [Fact]
    public void Output_equals_the_golden_file_byte_by_byte()
    {
        var expected = File.ReadAllBytes(Path.Combine(Examples, "install-nginx.yml"));

        var generated = new YamlPlaybookGenerator().Generate(GoldenInput());
        var actual = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(generated.Yaml);

        // Compared as text first for a readable diff, then byte by byte.
        Assert.Equal(Encoding.UTF8.GetString(expected), generated.Yaml);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Output_is_lf_utf8_without_bom_with_a_final_newline_and_its_sha256()
    {
        var generated = new YamlPlaybookGenerator().Generate(GoldenInput());
        var bytes = Encoding.UTF8.GetBytes(generated.Yaml);

        Assert.DoesNotContain('\r', generated.Yaml);
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..], "BOM");
        Assert.EndsWith("\n", generated.Yaml, StringComparison.Ordinal);
        Assert.False(generated.Yaml.EndsWith("\n\n", StringComparison.Ordinal));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), generated.Sha256);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(Examples, "install-nginx.yml")))), generated.Sha256);
    }

    [Fact]
    public void Line_map_of_the_golden_file()
    {
        var tasks = new YamlPlaybookGenerator().Generate(GoldenInput()).Tasks;

        Assert.Collection(
            tasks,
            t => AssertTask(t, 1, 9, 15, new() { ["name"] = 12, ["state"] = 14, ["update_cache"] = 15 }),
            t => AssertTask(t, 2, 16, 24, new() { ["content"] = 18, ["dest"] = 23, ["mode"] = 24 }),
            t => AssertTask(t, 3, 25, 28, new() { ["cmd"] = 28 }),
            t => AssertTask(t, 4, 29, 34, new() { ["name"] = 32, ["state"] = 33, ["enabled"] = 34 }));
    }

    [Fact]
    public void Line_map_matches_the_lines_of_the_golden_text()
    {
        // Cross-check against the file itself: each start line is "- name:", each param line starts with its key.
        var lines = File.ReadAllText(Path.Combine(Examples, "install-nginx.yml")).Split('\n');
        foreach (var task in new YamlPlaybookGenerator().Generate(GoldenInput()).Tasks)
        {
            Assert.StartsWith("    - name: ", lines[task.StartLine - 1], StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(lines[task.EndLine - 1]));
            foreach (var (name, line) in task.ParamLines)
            {
                Assert.StartsWith($"        {name}:", lines[line - 1], StringComparison.Ordinal);
            }
        }
    }

    private static void AssertTask(TaskLines task, int position, int start, int end, Dictionary<string, int> paramLines)
    {
        Assert.Equal(position, task.Position);
        Assert.Equal(start, task.StartLine);
        Assert.Equal(end, task.EndLine);
        Assert.Equal(paramLines.OrderBy(p => p.Key, StringComparer.Ordinal), task.ParamLines.OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    /// <summary>install-nginx.input.json with each task's <c>basicOptions</c> taken from reference/modules.json (§5.7).</summary>
    internal static PlaybookYamlInput GoldenInput()
    {
        var input = JsonNode.Parse(File.ReadAllText(Path.Combine(Examples, "install-nginx.input.json")))!.AsObject();
        var modules = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "agent-docs", "reference", "modules.json")))!["modules"]!
            .AsArray()
            .ToDictionary(m => m!["fqcn"]!.GetValue<string>(), m => m!["basicOptions"]!.AsArray().Select(o => o!.GetValue<string>()).ToList());

        var tasks = input["tasks"]!.AsArray().Select(t =>
        {
            var fqcn = t!["moduleFqcn"]!.GetValue<string>();
            var condition = t["condition"] is JsonObject c
                ? new TaskYamlCondition(c["fact"]!.GetValue<string>(), c["operator"]!.GetValue<string>(), c["value"]!.GetValue<string>())
                : null;
            return new TaskYamlInput(
                t["position"]!.GetValue<int>(),
                t["name"]!.GetValue<string>(),
                fqcn,
                t["params"]!.AsObject().DeepClone().AsObject(),
                modules[fqcn],
                condition,
                t["become"]?.GetValue<bool>(),
                t["changedWhen"]?.GetValue<bool>());
        }).ToList();

        return new PlaybookYamlInput(
            Guid.Parse(input["playbookId"]!.GetValue<string>()),
            input["versionNumber"]!.GetValue<int>(),
            input["playbookName"]!.GetValue<string>(),
            input["targetGroups"]!.AsArray().Select(g => g!.GetValue<string>()).ToList(),
            input["become"]!.GetValue<bool>(),
            input["gatherFacts"]!.GetValue<bool>(),
            tasks);
    }
}
