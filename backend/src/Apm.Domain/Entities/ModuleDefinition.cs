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

    /// <summary>Normalized options (denied options removed), served as <c>ModuleDefinition.options</c>.</summary>
    public JsonObject OptionsSchema { get; private set; }

    /// <summary>Rules between options from modules.json (<c>{}</c> when none).</summary>
    public JsonObject Constraints { get; private set; }

    public string[] BasicOptions { get; private set; }
    public string[] DeniedOptions { get; private set; }
    public string AnsibleVersion { get; private set; }
    public bool IsEnabled { get; private set; }
    public DateTimeOffset ImportedAt { get; private set; }

    /// <summary>First import of a module: new modules start enabled.</summary>
    public static ModuleDefinition Import(string fqcn, ModuleImportData data, DateTimeOffset now)
    {
        if (!ModuleFqcn.IsValid(fqcn))
        {
            throw new ArgumentException($"'{fqcn}' is not a valid FQCN.", nameof(fqcn));
        }

        var module = new ModuleDefinition { Fqcn = fqcn, IsEnabled = true };
        module.Apply(data, now);
        return module;
    }

    /// <summary>Re-import: replaces the imported metadata and settings, keeps <see cref="IsEnabled"/>.</summary>
    public void Refresh(ModuleImportData data, DateTimeOffset now) => Apply(data, now);

    /// <summary>Sets <see cref="IsEnabled"/>; returns <c>false</c> when it already had this value (nothing changed).</summary>
    public bool SetEnabled(bool enabled)
    {
        if (IsEnabled == enabled)
        {
            return false;
        }

        IsEnabled = enabled;
        return true;
    }

    private void Apply(ModuleImportData data, DateTimeOffset now)
    {
        if (data.BasicOptions.Intersect(data.DeniedOptions, StringComparer.Ordinal).Any())
        {
            throw new ArgumentException("An option cannot be both basic and denied.", nameof(data));
        }

        ShortDescription = data.ShortDescription;
        OptionsSchema = data.Options;
        Constraints = data.Constraints;
        BasicOptions = [.. data.BasicOptions];
        DeniedOptions = [.. data.DeniedOptions];
        AnsibleVersion = data.AnsibleVersion;
        ImportedAt = now;
    }
}

/// <summary>The imported and configured state of one module (everything except <see cref="ModuleDefinition.IsEnabled"/>).</summary>
public sealed record ModuleImportData(
    string ShortDescription,
    JsonObject Options,
    JsonObject Constraints,
    IReadOnlyList<string> BasicOptions,
    IReadOnlyList<string> DeniedOptions,
    string AnsibleVersion);
