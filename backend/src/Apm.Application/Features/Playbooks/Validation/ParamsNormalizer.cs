using System.Text.Json;
using System.Text.Json.Nodes;

namespace Apm.Application.Features.Playbooks.Validation;

/// <summary>
/// The two normalizations of level 1, which also define what a save stores (ansible-integration.md §4.2): empty option
/// values (<c>null</c>, <c>""</c>, <c>[]</c>, <c>{}</c>) are removed, and <c>\r\n</c> becomes <c>\n</c> in every string at
/// any depth (option values, list elements, dict values). The input is not modified.
/// </summary>
public static class ParamsNormalizer
{
    public static JsonObject Normalize(JsonObject source)
    {
        var result = new JsonObject();
        foreach (var (name, value) in source)
        {
            if (!IsEmpty(value))
            {
                result[name] = NormalizeNode(value!);
            }
        }

        return result;
    }

    public static bool IsEmpty(JsonNode? value) => value switch
    {
        null => true,
        JsonArray array => array.Count == 0,
        JsonObject obj => obj.Count == 0,
        JsonValue v => v.GetValueKind() == JsonValueKind.String && v.GetValue<string>().Length == 0,
        _ => false,
    };

    private static JsonNode? NormalizeNode(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (key, value) in obj)
                {
                    copy[key] = NormalizeNode(value);
                }

                return copy;
            case JsonArray array:
                var items = new JsonArray();
                foreach (var item in array)
                {
                    items.Add(NormalizeNode(item));
                }

                return items;
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                return JsonValue.Create(value.GetValue<string>().Replace("\r\n", "\n", StringComparison.Ordinal));
            default:
                return node.DeepClone();
        }
    }
}
