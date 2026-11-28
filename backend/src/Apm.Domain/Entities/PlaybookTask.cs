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
}
