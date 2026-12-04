using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Apm.AnsibleTooling.Contracts;

namespace Apm.AnsibleTooling.Validation;

/// <summary>
/// Issues of <c>ansible-playbook --syntax-check</c> (ansible-integration.md §6.1). ansible-core 2.22 reports an error as
/// a line <c>[ERROR]: &lt;message&gt;</c> (possibly continued on the following lines) and a line
/// <c>Origin: &lt;path&gt;:&lt;line&gt;:&lt;column&gt;</c>, possibly after blank lines. Syntax-check has no rule ids: every issue has
/// rule <c>syntax-check</c> and level <c>error</c>. Warnings are ignored.
/// </summary>
public static partial class SyntaxCheckOutputParser
{
    public const string Rule = "syntax-check";
    public const string Level = "error";

    /// <summary>Used when a run failed (exit 4) but its output has no <c>[ERROR]</c> line, so a failed run always has an issue.</summary>
    public const string FallbackMessage = "ansible-playbook --syntax-check reported an error; see the output.";

    private const string ErrorPrefix = "[ERROR]: ";
    private const string OriginPrefix = "Origin: ";

    /// <param name="output">The sanitized output: the playbook path is <c>playbook.yml</c>.</param>
    public static IReadOnlyList<ToolIssue> Parse(string output, bool failed)
    {
        var issues = new List<ToolIssue>();
        var lines = output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith(ErrorPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var message = new StringBuilder(lines[i][ErrorPrefix.Length..].Trim());
            int? line = null;
            int? column = null;

            // The message continues on the following lines; blank lines may separate it from its Origin line. It ends at
            // the Origin line, at the next message of Ansible ([ERROR]:, [WARNING]:, …) or at text after a blank line.
            var j = i + 1;
            var afterBlank = false;
            for (; j < lines.Length; j++)
            {
                var next = lines[j];
                if (next.StartsWith(OriginPrefix, StringComparison.Ordinal))
                {
                    (line, column) = ParseOrigin(next[OriginPrefix.Length..]);
                    break;
                }

                if (IsAnsibleMessage(next) || (afterBlank && !string.IsNullOrWhiteSpace(next)))
                {
                    j--;
                    break;
                }

                if (string.IsNullOrWhiteSpace(next))
                {
                    afterBlank = true;
                    continue;
                }

                message.Append('\n').Append(next.TrimEnd());
            }

            issues.Add(new ToolIssue(line, column, Rule, message.ToString(), Level));
            i = Math.Max(i, j);
        }

        if (failed && issues.Count == 0)
        {
            issues.Add(new ToolIssue(null, null, Rule, FallbackMessage, Level));
        }

        return issues;
    }

    /// <summary>A message line of Ansible's display: <c>[ERROR]: …</c>, <c>[WARNING]: …</c>, <c>[DEPRECATION WARNING]: …</c>.</summary>
    private static bool IsAnsibleMessage(string line) => AnsibleMessageRegex().IsMatch(line);

    [GeneratedRegex(@"^\[[A-Z][A-Z ]*\]: ", RegexOptions.CultureInvariant)]
    private static partial Regex AnsibleMessageRegex();

    /// <summary>Line and column only when the origin is the playbook (not e.g. the inventory).</summary>
    private static (int? Line, int? Column) ParseOrigin(string origin)
    {
        var match = OriginRegex().Match(origin.Trim());
        if (!match.Success || match.Groups["path"].Value != WorkDirectory.PlaybookFileName)
        {
            return (null, null);
        }

        var line = int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture);
        int? column = match.Groups["column"].Success ? int.Parse(match.Groups["column"].Value, CultureInfo.InvariantCulture) : null;
        return (line, column);
    }

    [GeneratedRegex(@"^(?<path>.+?):(?<line>[0-9]{1,9})(?::(?<column>[0-9]{1,9}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex OriginRegex();
}
