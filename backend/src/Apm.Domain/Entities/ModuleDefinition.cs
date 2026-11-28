using System.Text.Json.Nodes;

namespace Apm.Domain.Entities;

/// <summary>Imported <c>ansible-doc</c> metadata of one module plus APM settings (ansible-integration.md §3).</summary>
public class ModuleDefinition
{
    private ModuleDefinition()
    {
        Fqcn = string.Empty;
        ShortDescription = string.Empty;
        OptionsSchema = [];
        Constraints = [];
        BasicOptions = [];
        DeniedOptions = [];
        AnsibleVersion = string.Empty;
    }

    public string Fqcn { get; private set; }
    public string ShortDescription { get; private set; }
    public JsonObject OptionsSchema { get; private set; }
    public JsonObject Constraints { get; private set; }
    public string[] BasicOptions { get; private set; }
    public string[] DeniedOptions { get; private set; }
    public string AnsibleVersion { get; private set; }
    public bool IsEnabled { get; private set; }
    public DateTimeOffset ImportedAt { get; private set; }
}
