using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apm.Application.Interfaces;
using Apm.Infrastructure.Tests.Database;
using Apm.Infrastructure.Yaml;

namespace Apm.Infrastructure.Tests.Yaml;

/// <summary>
/// Keeps the generated-playbook fixtures of the DataLoader round trip (ansible-integration.md §5.2, open item #27) in
/// sync with the generator. For each hard case it generates the YAML and compares it byte by byte with
/// <c>backend/tests/Fixtures/generated/&lt;case&gt;.yml</c>, and builds <c>&lt;case&gt;.expected.json</c> from the C#
/// INPUT values (never from the YAML). <c>Apm.AnsibleTooling.Tests</c> loads each <c>.yml</c> with Ansible's DataLoader
/// in the tooling image and compares it with the expected JSON. Set <c>APM_REGENERATE_FIXTURES=1</c> to rewrite them.
/// </summary>
public sealed class GeneratedFixturesTests
{
    public const string RegenerateVariable = "APM_REGENERATE_FIXTURES";

    /// <summary>The marker the lookups in the fixtures would create; the tooling test asserts no such file appears.</summary>
    public const string MarkerPrefix = "/tmp/apm-rt-";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NewLine = "\n",

        // Every non-ASCII character as \uXXXX: an ASCII-only file that line-ending or encoding conversions cannot change.
        Encoder = JavaScriptEncoder.Default,
    };

    private static string FixtureDirectory => Path.Combine(RepositoryPaths.Root, "backend", "tests", "Fixtures", "generated");

    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Fixture_equals_the_generator_output_and_the_input(string name)
    {
        var input = Cases[name];
        var yaml = new YamlPlaybookGenerator().Generate(input).Yaml;
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var expectedJson = BuildExpected(input, Resolution, missing);

        // The trust of every user string is decided from Ansible's captured resolution, so every value must be in it.
        Assert.True(
            missing.Count == 0,
            $"{name}: add these values to the \"values\" of backend/tests/Fixtures/yaml11-unsafe-resolution.json and regenerate " +
            "it (backend/tests/Fixtures/README.md):\n" + string.Join(",\n", missing.Select(v => JsonSerializer.Serialize(new { value = v }))));

        var expected = JsonSerializer.Serialize(expectedJson, JsonOptions) + "\n";
        var yamlPath = Path.Combine(FixtureDirectory, name + ".yml");
        var expectedPath = Path.Combine(FixtureDirectory, name + ".expected.json");

        if (Environment.GetEnvironmentVariable(RegenerateVariable) == "1")
        {
            Directory.CreateDirectory(FixtureDirectory);
            File.WriteAllText(yamlPath, yaml, Utf8NoBom);
            File.WriteAllText(expectedPath, expected, Utf8NoBom);
        }

        const string hint = $" differs from the generator output; regenerate with {RegenerateVariable}=1 (backend/tests/Fixtures/README.md).";
        Assert.True(File.Exists(yamlPath), yamlPath + " is missing;" + hint);
        Assert.True(File.Exists(expectedPath), expectedPath + " is missing;" + hint);
        Assert.True(Utf8NoBom.GetBytes(yaml).AsSpan().SequenceEqual(File.ReadAllBytes(yamlPath)), yamlPath + hint);
        Assert.True(Utf8NoBom.GetBytes(expected).AsSpan().SequenceEqual(File.ReadAllBytes(expectedPath)), expectedPath + hint);
    }

    [Fact]
    public void The_fixture_directory_holds_exactly_the_cases()
    {
        var expected = Cases.Keys.SelectMany(n => new[] { n + ".expected.json", n + ".yml" }).Order(StringComparer.Ordinal);
        var actual = Directory.GetFiles(FixtureDirectory).Select(Path.GetFileName).Order(StringComparer.Ordinal);

        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// What Ansible must read, in its shape, from the input values: the play (<c>name</c>, <c>hosts</c> = groups joined
    /// with <c>:</c>, <c>become</c>, <c>gather_facts</c>, <c>tasks</c>) and each task (<c>name</c>, <c>when</c> per §5.4,
    /// <c>become</c>, <c>changed_when</c>, <c>&lt;fqcn&gt;: params</c>). <c>trustedPaths</c> (ordinal order) are the values
    /// written without <c>!unsafe</c>: <c>hosts</c>, every <c>when</c>, and every user string D-17 exempts – decided from
    /// the INPUT value and Ansible's captured resolution (<paramref name="resolution"/>: its result is not <c>str</c>
    /// and the value is template-free), never from the generator or its classifier. A user string missing from the
    /// resolution is added to <paramref name="missing"/>.
    /// </summary>
    internal static JsonObject BuildExpected(PlaybookYamlInput input, IReadOnlyDictionary<string, string> resolution, ISet<string> missing)
    {
        var trusted = new SortedSet<string>(StringComparer.Ordinal) { "/0/hosts" };

        void UserString(string path, string value)
        {
            if (!resolution.TryGetValue(value, out var result))
            {
                missing.Add(value);
            }
            else if (result != "str" && IsTemplateFree(value))
            {
                trusted.Add(path);
            }
        }

        void UserStrings(string path, JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (key, child) in obj)
                    {
                        UserStrings($"{path}/{key}", child);
                    }

                    break;
                case JsonArray array:
                    for (var index = 0; index < array.Count; index++)
                    {
                        UserStrings($"{path}/{index}", array[index]);
                    }

                    break;
                case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                    UserString(path, value.GetValue<string>());
                    break;
            }
        }

        UserString("/0/name", input.PlaybookName);
        var tasks = new JsonArray();
        for (var i = 0; i < input.Tasks.Count; i++)
        {
            var task = input.Tasks[i];
            var node = new JsonObject { ["name"] = task.Name };
            if (task.Name is not null)
            {
                UserString($"/0/tasks/{i}/name", task.Name);
            }

            UserStrings($"/0/tasks/{i}/{task.ModuleFqcn}", task.Params);
            if (task.Condition is { } c)
            {
                node["when"] = $"ansible_facts['{c.Fact}'] {c.Operator} '{c.Value}'";
                trusted.Add($"/0/tasks/{i}/when");
            }

            if (task.Become is { } become)
            {
                node["become"] = become;
            }

            if (task.ChangedWhen is { } changedWhen)
            {
                node["changed_when"] = changedWhen;
            }

            node[task.ModuleFqcn] = task.Params.DeepClone();
            tasks.Add(node);
        }

        var play = new JsonObject
        {
            ["name"] = input.PlaybookName,
            ["hosts"] = string.Join(':', input.TargetGroups),
            ["become"] = input.Become,
            ["gather_facts"] = input.GatherFacts,
            ["tasks"] = tasks,
        };

        return new JsonObject
        {
            ["playbook"] = new JsonArray { play },
            ["trustedPaths"] = new JsonArray([.. trusted.Select(p => (JsonNode?)p)]),
        };
    }

    /// <summary>
    /// The D-17 allow-list, written out here on purpose (not the generator's): the value, without one trailing "\n",
    /// consists only of letters, digits, space, tab and <c>._:+~&lt;=-</c>.
    /// </summary>
    internal static bool IsTemplateFree(string value)
    {
        var text = value.EndsWith('\n') ? value[..^1] : value;
        return text.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9')
            or ' ' or '\t' or '.' or '_' or ':' or '+' or '~' or '<' or '=' or '-');
    }

    /// <summary>
    /// Ansible's reading of each value tagged <c>!unsafe</c> (double-quoted style; every style agrees, checked by
    /// Yaml11ResolutionTests), from <c>backend/tests/Fixtures/yaml11-unsafe-resolution.json</c>.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Resolution =
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "backend", "tests", "Fixtures", "yaml11-unsafe-resolution.json")))!["values"]!
            .AsArray()
            .ToDictionary(v => v!["value"]!.GetValue<string>(), v => v!["results"]!["double-quoted"]!.GetValue<string>(), StringComparer.Ordinal);

    private static readonly Dictionary<string, IReadOnlyList<string>> BasicOptions = LoadBasicOptions();

    /// <summary>The hard cases of #27. Params are parsed from JSON text, as the generator reads stored <c>jsonb</c>.</summary>
    internal static readonly IReadOnlyDictionary<string, PlaybookYamlInput> Cases = new Dictionary<string, PlaybookYamlInput>(StringComparer.Ordinal)
    {
        // Strings that YAML 1.1 (PyYAML) would resolve as bool, null, int, float, timestamp, merge or value if plain.
        ["yaml11-strings"] = Playbook(
            "yes", ["yes"],
            Task("on", "ansible.builtin.copy",
                """{"content": "no", "dest": "~", "mode": "0644", "owner": "2024-01-31", "group": "1.0"}"""),
            Task("null", "ansible.builtin.lineinfile",
                """{"path": "=", "line": "<<", "regexp": "1e-05", "insertafter": "0x1F", "insertbefore": "12:30"}"""),
            Task("OFF", "ansible.builtin.apt",
                """{"name": ["yes", "off", "1", "1_000", "-.inf", ".NaN", "true", "Null", "2024-01-31 10:00:00"]}"""),
            // dict values and keys (no imported option is a dict, §3.4; the generator handles any object).
            Task("~", "ansible.builtin.debug", """{"msg": {"yes": "on", "1": "null", "1.5": "~", "<<": "="}}""")),

        // Numbers: the §5.2 float form (1.0e-05, 1.0e+30), an integral float written as an integer, ints, booleans.
        ["numbers"] = Playbook(
            "Numbers", ["web"],
            Task("Small float", "ansible.builtin.user", """{"name": "a", "expires": 1e-05}"""),
            Task("Large float", "ansible.builtin.user", """{"name": "b", "expires": 1e30}"""),
            Task("Half", "ansible.builtin.user", """{"name": "c", "expires": 0.5}"""),
            Task("Integral float", "ansible.builtin.user", """{"name": "d", "expires": 3.0}"""),
            Task("Negative float", "ansible.builtin.user", """{"name": "e", "expires": -2.5}"""),
            Task("Integers and booleans", "ansible.builtin.wait_for",
                """{"timeout": 300, "port": 8080, "delay": 0, "sleep": -1, "active_connection_states": ["ESTABLISHED"]}""",
                become: false, changedWhen: true),
            Task("Booleans", "ansible.builtin.apt", """{"name": ["nginx"], "update_cache": true, "autoremove": false}""")),

        // Line breaks and characters a literal block must not carry raw; block scalar chomping; non-ASCII.
        ["text"] = Playbook(
            "Zażółć gęślą jaźń 🚀", ["yes", "no"],
            Task("Separators", "ansible.builtin.copy",
                "{\"content\": \"para\\u2029graph\\u0085next\\rcr\\ttab\", \"dest\": \"/tmp/a\", \"mode\": \"0600\"}"),
            Task("Strip", "ansible.builtin.copy", """{"content": "a\nb", "dest": "/tmp/b", "mode": "0600"}"""),
            Task("Clip", "ansible.builtin.copy", """{"content": "a\n\tb\n", "dest": "/tmp/c", "mode": "0600"}"""),
            Task("Keep", "ansible.builtin.copy", """{"content": "a\nb\n\n\n", "dest": "/tmp/d", "mode": "0600"}"""),
            Task("Leading space", "ansible.builtin.copy", """{"content": " a\nb\n", "dest": "/tmp/e", "mode": "0600"}"""),
            Task("Trailing space", "ansible.builtin.copy", """{"content": "a \nb\n", "dest": "/tmp/f", "mode": "0600"}"""),
            Task("Whitespace-only line", "ansible.builtin.copy", """{"content": "a\n  \nb\n", "dest": "/tmp/g", "mode": "0600"}"""),
            Task("Leading line break", "ansible.builtin.copy", """{"content": "\na\n", "dest": "/tmp/h", "mode": "0600"}"""),
            Task("Line separator in a block", "ansible.builtin.copy",
                "{\"content\": \"a\\u2028b\\nc\\n\", \"dest\": \"/tmp/i\", \"mode\": \"0600\"}"),
            Task("Non-ASCII ✓ 🚀", "ansible.builtin.debug", "{\"msg\": \"Größe: 𝄞 \\\"quoted\\\" \\\\ back\\\\slash: # not a comment\"}")),

        // Templating attempts: every place user text reaches must stay literal, nothing may run.
        ["lookups"] = Playbook(
            "{{ lookup('pipe','touch /tmp/apm-rt-play') }}", ["web", "database"],
            Task("{{ lookup('pipe','touch /tmp/apm-rt-task') }}", "ansible.builtin.apt",
                """{"name": ["{{ lookup('pipe','touch /tmp/apm-rt-list') }}"], "state": "present"}""",
                condition: new TaskYamlCondition("os_family", "==", "Debian")),
            Task("Block", "ansible.builtin.copy",
                """{"content": "{% for x in lookup('pipe','touch /tmp/apm-rt-block') %}\n{{ x }}\n{% endfor %}\n", "dest": "/tmp/{{ lookup('pipe','touch /tmp/apm-rt-param') }}", "mode": "0600"}""",
                become: true),
            Task("Dict", "ansible.builtin.debug", """{"msg": {"k": "{{ lookup('pipe','touch /tmp/apm-rt-dict') }}", "c": "{# comment #}"}}"""),
            Task("Command", "ansible.builtin.command", """{"cmd": "echo {{ lookup('pipe','touch /tmp/apm-rt-cmd') }}"}""",
                condition: new TaskYamlCondition("distribution_major_version", "!=", "12"), changedWhen: false)),
    };

    private static PlaybookYamlInput Playbook(string name, string[] groups, params TaskYamlInput[] tasks) =>
        new(
            Guid.Parse("00000000-0000-0000-0000-0000000000f0"),
            1,
            name,
            groups,
            Become: true,
            GatherFacts: true,
            [.. tasks.Select((t, i) => t with { Position = i + 1 })]);

    private static TaskYamlInput Task(
        string name,
        string fqcn,
        string paramsJson,
        TaskYamlCondition? condition = null,
        bool? become = null,
        bool? changedWhen = null) =>
        new(0, name, fqcn, JsonNode.Parse(paramsJson)!.AsObject(), BasicOptions[fqcn], condition, become, changedWhen);

    private static Dictionary<string, IReadOnlyList<string>> LoadBasicOptions() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "agent-docs", "reference", "modules.json")))!["modules"]!
            .AsArray()
            .ToDictionary(
                m => m!["fqcn"]!.GetValue<string>(),
                IReadOnlyList<string> (m) => [.. m!["basicOptions"]!.AsArray().Select(o => o!.GetValue<string>())],
                StringComparer.Ordinal);
}
