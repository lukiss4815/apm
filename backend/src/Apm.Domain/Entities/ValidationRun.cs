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

    /// <summary>
    /// A run of <paramref name="tool"/> on the YAML with hash <paramref name="yamlSha256"/> (ansible-integration.md §6.3).
    /// All runs of one validate request share <paramref name="createdAt"/>.
    /// </summary>
    public static ValidationRun Create(
        Guid versionId,
        ValidationTool tool,
        string? toolVersion,
        bool success,
        JsonArray issues,
        string output,
        string yamlSha256,
        int? durationMs,
        Guid createdBy,
        DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrEmpty(yamlSha256);
        if (durationMs is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "The duration cannot be negative.");
        }

        return new ValidationRun
        {
            Id = Guid.CreateVersion7(createdAt),
            VersionId = versionId,
            Tool = tool,
            ToolVersion = toolVersion,
            Success = success,
            Issues = issues,
            Output = output,
            YamlSha256 = yamlSha256,
            DurationMs = durationMs,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
        };
    }
}
