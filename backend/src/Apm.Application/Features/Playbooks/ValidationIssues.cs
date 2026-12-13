using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks;

/// <summary>
/// Maps a tool finding to a <c>ValidationIssue</c> (ansible-integration.md §6.4) with the line map of the validated YAML
/// (§5.6): <c>taskPosition</c> = the task whose line range contains the issue line (<c>null</c> for the play),
/// <c>field</c> = the param whose key is on that line, otherwise best effort from the message, otherwise <c>null</c>.
/// </summary>
public static partial class ValidationIssueMapper
{
    public const string SyntaxCheckRule = "syntax-check";
    public const string Error = "error";
    public const string Warning = "warning";

    public static ValidationIssueDto Map(ToolFinding finding, ValidationTool tool, IReadOnlyList<TaskLines> taskLines)
    {
        var task = finding.Line is { } line
            ? taskLines.FirstOrDefault(t => t.StartLine <= line && line <= t.EndLine)
            : null;

        string? field = null;
        if (task is not null)
        {
            field = task.ParamLines.FirstOrDefault(p => p.Value == finding.Line).Key ?? FieldFromMessage(finding.Message);
        }

        return tool == ValidationTool.SyntaxCheck
            ? new ValidationIssueDto(task?.Position, field, SyntaxCheckRule, finding.Message, Error)
            : new ValidationIssueDto(task?.Position, field, finding.Rule, finding.Message, SeverityOf(finding.Level));
    }

    /// <summary>
    /// SARIF <c>error</c> → error; <c>warning</c>, <c>note</c> and <c>none</c> → warning (does not block submit); any other
    /// value fails closed as an error.
    /// </summary>
    public static string SeverityOf(string level) => level switch
    {
        "warning" or "note" or "none" => Warning,
        _ => Error,
    };

    /// <summary>The message patterns of §6.4; for a list of names the first one, and only a plain option name.</summary>
    internal static string? FieldFromMessage(string message)
    {
        foreach (var pattern in new[] { ValueOfPattern(), UnsupportedPattern(), MissingRequiredPattern() })
        {
            var match = pattern.Match(message);
            if (!match.Success)
            {
                continue;
            }

            // The first listed name ("pkg_name, foo. Supported parameters include: …" → pkg_name), only a plain option name.
            var first = LeadingOptionName().Match(match.Groups[1].Value);
            return first.Success ? first.Groups[1].Value : null;
        }

        return null;
    }

    [GeneratedRegex(@"value of (\S+) must be", RegexOptions.CultureInvariant)]
    private static partial Regex ValueOfPattern();

    // Lazy: Ansible appends "Supported parameters include: …", which a greedy ".*: " would capture instead.
    [GeneratedRegex(@"Unsupported parameters for .*?: (.+)", RegexOptions.CultureInvariant)]
    private static partial Regex UnsupportedPattern();

    [GeneratedRegex(@"missing required arguments: (.+)", RegexOptions.CultureInvariant)]
    private static partial Regex MissingRequiredPattern();

    [GeneratedRegex(@"\A\s*['""]?([A-Za-z0-9_]+)(?=['""]?(?:[\s,.]|\z))", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingOptionName();
}

/// <summary>Conversion between stored runs (<c>issues</c> jsonb in the API shape) and the API DTOs.</summary>
public static class ValidationRunMapping
{
    public static string ToolName(ValidationTool tool) => tool switch
    {
        ValidationTool.SyntaxCheck => "syntax-check",
        ValidationTool.AnsibleLint => "ansible-lint",
        _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, null),
    };

    /// <summary>The stored form of the issues: every property always present (nullable ones as <c>null</c>).</summary>
    public static JsonArray ToJson(IEnumerable<ValidationIssueDto> issues)
    {
        var array = new JsonArray();
        foreach (var issue in issues)
        {
            array.Add(new JsonObject
            {
                ["taskPosition"] = issue.TaskPosition,
                ["field"] = issue.Field,
                ["rule"] = issue.Rule,
                ["message"] = issue.Message,
                ["severity"] = issue.Severity,
            });
        }

        return array;
    }

    public static ValidationRunDto ToDto(ValidationRun run) =>
        new(
            run.Id,
            ToolName(run.Tool),
            run.ToolVersion,
            run.Success,
            run.Issues.Select(ToIssue).ToList(),
            run.Output,
            run.YamlSha256,
            run.DurationMs,
            run.CreatedAt);

    private static ValidationIssueDto ToIssue(JsonNode? node)
    {
        var issue = node?.AsObject() ?? throw new InvalidOperationException("A stored validation issue is not an object.");
        return new ValidationIssueDto(
            issue["taskPosition"]?.GetValue<int>(),
            issue["field"]?.GetValue<string>(),
            issue["rule"]?.GetValue<string>() ?? string.Empty,
            issue["message"]?.GetValue<string>() ?? string.Empty,
            issue["severity"]?.GetValue<string>() ?? ValidationIssueMapper.Error);
    }
}
