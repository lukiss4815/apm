using System.Text.Json;
using System.Text.Json.Nodes;

namespace Apm.Application.Features.Modules.ImportModules;

/// <summary>A <c>doc</c> object that does not have the shape the normalization expects.</summary>
public sealed class ModuleDocFormatException(string message) : Exception(message);

/// <summary>
/// Normalization of <c>ansible-doc</c> metadata (ansible-integration.md §3.4). A whitelist: each option keeps exactly the
/// properties of the contract's <c>ModuleOption</c> schema; every other key is dropped, including keys a future
/// ansible-core adds. From the <c>doc</c> object only <c>short_description</c> and <c>options</c> are used.
/// </summary>
public static class ModuleDocNormalizer
{
    public static string ShortDescription(JsonObject doc) =>
        doc["short_description"] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : string.Empty;

    /// <summary>The canonical option names of a <c>doc</c> object (aliases are not included).</summary>
    public static IReadOnlyCollection<string> OptionNames(JsonObject doc) =>
        doc["options"] is JsonObject options ? options.Select(o => o.Key).ToList() : [];

    /// <summary>The normalized option map of a <c>doc</c> object, without the <paramref name="denied"/> options.</summary>
    public static JsonObject Options(JsonObject doc, IReadOnlyCollection<string> denied) =>
        doc["options"] switch
        {
            null => [],
            JsonObject options => NormalizeOptions(options, denied),
            _ => throw new ModuleDocFormatException("'options' is not an object."),
        };

    private static JsonObject NormalizeOptions(JsonObject options, IReadOnlyCollection<string> denied)
    {
        var result = new JsonObject();
        foreach (var (name, option) in options)
        {
            if (denied.Contains(name, StringComparer.Ordinal))
            {
                continue;
            }

            result[name] = NormalizeOption(name, option);
        }

        return result;
    }

    private static JsonObject NormalizeOption(string name, JsonNode? node)
    {
        if (node is not JsonObject option)
        {
            throw new ModuleDocFormatException($"Option '{name}' is not an object.");
        }

        // A missing type means str (e.g. package.name, package.state, package.use).
        var result = new JsonObject
        {
            ["type"] = option["type"] is JsonValue type && type.GetValueKind() == JsonValueKind.String ? type.GetValue<string>() : "str",
        };

        CopyIfPresent(option, result, "elements");
        CopyIfPresent(option, result, "required");

        // An explicit null default stays present: absent = no default, null = the default is null (api.md §1).
        if (option.TryGetPropertyValue("default", out var defaultValue))
        {
            result["default"] = defaultValue?.DeepClone();
        }

        switch (option["choices"])
        {
            case JsonArray list:
                result["choices"] = list.DeepClone();
                break;
            case JsonObject map:
                // Map value → description (file.state, dnf.use_backend): keys in order + the descriptions.
                result["choices"] = new JsonArray(map.Select(c => (JsonNode?)JsonValue.Create(c.Key)).ToArray());
                result["choiceDescriptions"] = new JsonObject(map.Select(c =>
                    KeyValuePair.Create(c.Key, (JsonNode?)JsonValue.Create(Text(c.Value)))));
                break;
        }

        CopyIfPresent(option, result, "aliases");

        switch (option["description"])
        {
            case JsonArray paragraphs:
                result["description"] = new JsonArray(paragraphs.Select(p => (JsonNode?)JsonValue.Create(Text(p))).ToArray());
                break;
            case JsonValue single when single.GetValueKind() == JsonValueKind.String:
                result["description"] = new JsonArray(JsonValue.Create(single.GetValue<string>()));
                break;
        }

        if (option["suboptions"] is JsonObject suboptions)
        {
            result["suboptions"] = NormalizeOptions(suboptions, []);
        }

        return result;
    }

    private static void CopyIfPresent(JsonObject source, JsonObject target, string key)
    {
        if (source.TryGetPropertyValue(key, out var value) && value is not null)
        {
            target[key] = value.DeepClone();
        }
    }

    /// <summary>A text value; a list of paragraphs is joined with a space; anything else is its JSON text.</summary>
    private static string Text(JsonNode? node) => node switch
    {
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        JsonArray a => string.Join(" ", a.Select(Text)),
        null => string.Empty,
        _ => node.ToJsonString(),
    };
}
