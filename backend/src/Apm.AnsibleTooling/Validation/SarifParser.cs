using System.Text.Json;
using Apm.AnsibleTooling.Contracts;

namespace Apm.AnsibleTooling.Validation;

/// <summary>
/// Issues of <c>ansible-lint -f sarif</c> (ansible-integration.md §6.2), parsed from the complete lint stdout:
/// <c>runs[0].results[]</c> → <c>ruleId</c>, <c>message.text</c>, <c>level</c> and
/// <c>locations[0].physicalLocation.region.startLine/startColumn</c>. The message is completed with the rule's
/// <c>shortDescription</c> (<see cref="ComposeMessage"/>).
/// </summary>
public static class SarifParser
{
    /// <summary>The SARIF default when a result has no <c>level</c>.</summary>
    public const string DefaultLevel = "warning";

    /// <summary>Rule of the fallback issue of a failed lint run without results, and of a result without <c>ruleId</c>.</summary>
    public const string FallbackRule = "ansible-lint";

    /// <summary>Used when lint failed (exit 2) without a SARIF result, so a failed run always has an issue.</summary>
    public const string FallbackMessage = "ansible-lint reported a failure without a finding; see the output.";

    /// <summary>
    /// Rules whose message is the same for every finding (checked in the ansible-lint 26.11.0 sources; an in-image test
    /// compares two findings of each). SARIF has one <c>shortDescription</c> per rule – the message of its first finding – so only for
    /// these rules it also explains the later ones. A rule missing here only loses that explanation.
    /// </summary>
    public static readonly IReadOnlySet<string> RulesWithConstantMessage = new HashSet<string>(StringComparer.Ordinal)
    {
        "avoid-implicit",
        "command-instead-of-shell",
        "inline-env-var",
        "latest[git]",
        "name[casing]",
        "no-changed-when",
        "no-relative-paths",
        "no-tabs",
        "package-latest",
        "risky-file-permissions",
        "risky-shell-pipe",
    };

    /// <summary>
    /// <c>false</c> when the output is not a SARIF document with at least one run whose <c>results</c> is an array (or
    /// absent) – a tool failure, never a partial parse.
    /// </summary>
    public static bool TryParse(string sarif, out IReadOnlyList<ToolIssue> issues)
    {
        issues = [];
        try
        {
            using var document = JsonDocument.Parse(sarif);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("runs", out var runs)
                || runs.ValueKind != JsonValueKind.Array
                || runs.GetArrayLength() == 0
                || runs[0].ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!runs[0].TryGetProperty("results", out var results))
            {
                return true;
            }

            if (results.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var ruleTexts = ReadRuleTexts(runs[0]);
            var seenRules = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<ToolIssue>();
            foreach (var result in results.EnumerateArray())
            {
                if (result.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                var (line, column) = ReadRegion(result);
                var ruleId = NonBlank(GetString(result, "ruleId"));
                var text = result.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object
                    ? GetString(message, "text")
                    : null;
                list.Add(new ToolIssue(
                    line,
                    column,
                    // ruleId is optional in SARIF; the API requires a non-empty rule and level (an issue without one is an
                    // inconsistent response → 503), so a missing, empty or blank value gets a fixed fallback.
                    ruleId ?? FallbackRule,
                    ComposeMessage(
                        text,
                        ruleId is null ? null : ruleTexts.GetValueOrDefault(ruleId),
                        ruleTextApplies: ruleId is not null && (seenRules.Add(ruleId) || RulesWithConstantMessage.Contains(ruleId))),
                    NonBlank(GetString(result, "level")) ?? DefaultLevel));
            }

            issues = list;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// What the rule wants, then what ansible-lint says about this finding (often only the task name); never an empty or
    /// repeated text (ansible-integration.md §6.2).
    /// </summary>
    /// <param name="ruleTextApplies"><c>false</c> when the rule text may describe another finding of the same rule.</param>
    internal static string ComposeMessage(string? text, string? ruleText, bool ruleTextApplies)
    {
        text = text?.Trim() ?? string.Empty;
        ruleText = ruleText?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return ruleText;
        }

        if (!ruleTextApplies || text.Contains(ruleText, StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        return ruleText.Contains(text, StringComparison.OrdinalIgnoreCase) ? ruleText : $"{ruleText} ({text})";
    }

    /// <summary>
    /// <c>tool.driver.rules[]</c>: id → <c>shortDescription.text</c>. Only an explanation: anything missing or of another type
    /// is skipped, never a tool failure.
    /// </summary>
    private static Dictionary<string, string> ReadRuleTexts(JsonElement run)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        if (run.TryGetProperty("tool", out var tool)
            && tool.ValueKind == JsonValueKind.Object
            && tool.TryGetProperty("driver", out var driver)
            && driver.ValueKind == JsonValueKind.Object
            && driver.TryGetProperty("rules", out var rules)
            && rules.ValueKind == JsonValueKind.Array)
        {
            foreach (var rule in rules.EnumerateArray())
            {
                if (rule.ValueKind == JsonValueKind.Object
                    && GetString(rule, "id") is { } id
                    && rule.TryGetProperty("shortDescription", out var description)
                    && description.ValueKind == JsonValueKind.Object
                    && GetString(description, "text") is { } text)
                {
                    texts.TryAdd(id, text);
                }
            }
        }

        return texts;
    }

    /// <summary>
    /// Line and column only when the location is the playbook (<c>artifactLocation.uri</c> = <c>playbook.yml</c>, relative
    /// to the work directory) – a location in another file (e.g. <c>.ansible-lint</c>) would map to the wrong task (§6.4).
    /// </summary>
    private static (int? Line, int? Column) ReadRegion(JsonElement result)
    {
        if (result.TryGetProperty("locations", out var locations)
            && locations.ValueKind == JsonValueKind.Array
            && locations.GetArrayLength() > 0
            && locations[0].ValueKind == JsonValueKind.Object
            && locations[0].TryGetProperty("physicalLocation", out var physical)
            && physical.ValueKind == JsonValueKind.Object
            && physical.TryGetProperty("artifactLocation", out var artifact)
            && artifact.ValueKind == JsonValueKind.Object
            && GetString(artifact, "uri") == WorkDirectory.PlaybookFileName
            && physical.TryGetProperty("region", out var region)
            && region.ValueKind == JsonValueKind.Object)
        {
            return (GetInt(region, "startLine"), GetInt(region, "startColumn"));
        }

        return (null, null);
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? NonBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static int? GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;
}
