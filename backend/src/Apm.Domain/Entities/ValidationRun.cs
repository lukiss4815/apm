using System.Text.Json.Nodes;

namespace Apm.Domain.Entities;

/// <summary>Immutable record of one tool run on the YAML identified by <see cref="YamlSha256"/>.</summary>
public class ValidationRun
{
    private ValidationRun()
    {
        Issues = [];
        Output = string.Empty;
        YamlSha256 = string.Empty;
    }

    public Guid Id { get; private set; }
    public Guid VersionId { get; private set; }
    public ValidationTool Tool { get; private set; }
    public string? ToolVersion { get; private set; }
    public bool Success { get; private set; }
    public JsonArray Issues { get; private set; }
    public string Output { get; private set; }
    public string YamlSha256 { get; private set; }
    public int? DurationMs { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
