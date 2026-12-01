using System.Text.Json.Nodes;

namespace Apm.Domain.Entities;

/// <summary>One task of a version. The run condition is structured (fact, operator, value); free-form Jinja is never accepted.</summary>
public class PlaybookTask
{
    private PlaybookTask()
    {
        Name = string.Empty;
        ModuleFqcn = string.Empty;
        Params = [];
    }

    public Guid Id { get; private set; }
    public Guid VersionId { get; private set; }
    public int Position { get; private set; }
    public string Name { get; private set; }
    public string ModuleFqcn { get; private set; }

    /// <summary>Module parameters as a JSON object with literal values.</summary>
    public JsonObject Params { get; private set; }

    public string? WhenFact { get; private set; }
    public string? WhenOperator { get; private set; }
    public string? WhenValue { get; private set; }

    /// <summary><c>null</c> = inherit from the play.</summary>
    public bool? Become { get; private set; }

    /// <summary><c>null</c> = not emitted.</summary>
    public bool? ChangedWhen { get; private set; }

    /// <summary>The structured condition, or <c>null</c>.</summary>
    public TaskCondition? Condition =>
        WhenFact is null || WhenOperator is null || WhenValue is null ? null : new TaskCondition(WhenFact, WhenOperator, WhenValue);

    internal static PlaybookTask Create(Guid versionId, int position, TaskContent content, DateTimeOffset now)
    {
        var task = new PlaybookTask { Id = Guid.CreateVersion7(now), VersionId = versionId };
        task.Apply(position, content);
        return task;
    }

    /// <summary>Copy for a new Draft: new id, same content (params deep-cloned).</summary>
    internal PlaybookTask CopyTo(Guid versionId, DateTimeOffset now) =>
        Create(versionId, Position, ToContent() with { Id = null }, now);

    internal void Update(int position, TaskContent content) => Apply(position, content);

    public TaskContent ToContent() =>
        new(Id, Name, ModuleFqcn, (JsonObject)Params.DeepClone(), Condition, Become, ChangedWhen);

    private void Apply(int position, TaskContent content)
    {
        Position = position;
        Name = content.Name;
        ModuleFqcn = content.ModuleFqcn;
        Params = (JsonObject)content.Params.DeepClone();
        WhenFact = content.Condition?.Fact;
        WhenOperator = content.Condition?.Operator;
        WhenValue = content.Condition?.Value;
        Become = content.Become;
        ChangedWhen = content.ChangedWhen;
    }
}

/// <summary>Structured run condition (CHECKs <c>playbook_tasks_when_*</c>, rules in <see cref="TaskConditionRules"/>).</summary>
public sealed record TaskCondition(string Fact, string Operator, string Value);

/// <summary>
/// Content of one task as saved. <see cref="Id"/> = an existing task of the Draft to keep, <c>null</c> = a new task.
/// The values have passed level 1; <see cref="Params"/> are the normalized ones (ansible-integration.md §4.2).
/// </summary>
public sealed record TaskContent(
    Guid? Id,
    string Name,
    string ModuleFqcn,
    JsonObject Params,
    TaskCondition? Condition,
    bool? Become,
    bool? ChangedWhen);
