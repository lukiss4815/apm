using System.Text.Json;
using Apm.AnsibleTooling.Contracts;

namespace Apm.AnsibleTooling.Validation;

/// <summary>
/// Issues of <c>ansible-lint -f sarif</c> (ansible-integration.md §6.2), parsed from the complete lint stdout:
/// <c>runs[0].results[]</c> → <c>ruleId</c>, <c>message.text</c>, <c>level</c> and
/// <c>locations[0].physicalLocation.region.startLine/startColumn</c>.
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

            var list = new List<ToolIssue>();
            foreach (var result in results.EnumerateArray())
            {
                if (result.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                var (line, column) = ReadRegion(result);
                list.Add(new ToolIssue(
                    line,
                    column,
                    // ruleId is optional in SARIF; the API requires a non-empty rule and level (an issue without one is an
                    // inconsistent response → 503), so a missing, empty or blank value gets a fixed fallback.
                    NonBlank(GetString(result, "ruleId")) ?? FallbackRule,
                    result.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object
                        ? GetString(message, "text") ?? string.Empty
                        : string.Empty,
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
