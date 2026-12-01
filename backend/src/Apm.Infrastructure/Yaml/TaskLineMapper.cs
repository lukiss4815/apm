using Apm.Application.Interfaces;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Apm.Infrastructure.Yaml;

/// <summary>
/// Line map of ansible-integration.md §5.6, read back from the emitted YAML with YamlDotNet's parser: per task item its
/// start line, its last content line and the line of each param key (all 1-based).
/// </summary>
internal static class TaskLineMapper
{
    private static readonly HashSet<string> TaskKeywords = new(["name", "when", "become", "changed_when"], StringComparer.Ordinal);

    public static IReadOnlyList<TaskLines> Map(string yaml, IReadOnlyList<TaskYamlInput> tasks)
    {
        var items = ReadTaskItems(yaml);
        var lines = yaml.Split('\n');

        // The file ends with "\n", so the last element of the split is the empty text after it.
        var lastLine = lines.Length - 1;
        var result = new List<TaskLines>(tasks.Count);
        for (var k = 0; k < Math.Min(items.Count, tasks.Count); k++)
        {
            var (start, paramLines) = items[k];

            // Everything up to the next task belongs to this one (tasks is the last key of the only play).
            var end = k + 1 < items.Count ? items[k + 1].Start - 1 : lastLine;
            while (end > start && string.IsNullOrWhiteSpace(lines[end - 1]))
            {
                end--; // trailing blank lines of a |+ block are not content lines
            }

            result.Add(new TaskLines(tasks[k].Position, start, end, paramLines));
        }

        return result;
    }

    private static List<(int Start, IReadOnlyDictionary<string, int> ParamLines)> ReadTaskItems(string yaml)
    {
        var items = new List<(int, IReadOnlyDictionary<string, int>)>();
        var parser = new Parser(new StringReader(yaml));
        parser.Consume<StreamStart>();
        parser.Consume<DocumentStart>();
        parser.Consume<SequenceStart>();
        parser.Consume<MappingStart>();

        while (!parser.Accept<MappingEnd>(out _))
        {
            var key = parser.Consume<Scalar>();
            if (key.Value != "tasks" || !parser.TryConsume<SequenceStart>(out _))
            {
                parser.SkipThisAndNestedEvents();
                continue;
            }

            while (!parser.TryConsume<SequenceEnd>(out _))
            {
                items.Add(ReadTask(parser));
            }
        }

        return items;
    }

    private static (int Start, IReadOnlyDictionary<string, int> ParamLines) ReadTask(IParser parser)
    {
        var start = parser.Consume<MappingStart>();
        var paramLines = new Dictionary<string, int>(StringComparer.Ordinal);
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            var key = parser.Consume<Scalar>();
            if (TaskKeywords.Contains(key.Value) || !parser.TryConsume<MappingStart>(out _))
            {
                parser.SkipThisAndNestedEvents();
                continue;
            }

            // The module key: its mapping holds the params.
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var param = parser.Consume<Scalar>();
                paramLines[param.Value] = (int)param.Start.Line;
                parser.SkipThisAndNestedEvents();
            }
        }

        return ((int)start.Start.Line, paramLines);
    }
}
