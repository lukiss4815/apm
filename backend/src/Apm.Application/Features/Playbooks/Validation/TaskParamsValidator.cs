using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks.Validation;

/// <summary>
/// Level-1 rules for the params of one task (ansible-integration.md §4.1, §4.3), applied to already normalized params.
/// Returns the params without every element that has an error (for preview, §5.2): an unknown or denied option, an option
/// with <c>suboptions</c> or an unsupported type, a wrong type or choice, a bad string, a URL with credentials (that param)
/// and an invalid <c>dict</c> entry (that entry).
/// </summary>
public static class TaskParamsValidator
{
    public const string DictKeyPattern = "^[A-Za-z0-9_.-]{1,128}$";

    private static readonly string[] ScalarTypes = ["str", "path", "raw", "bool", "int", "float"];

    /// <summary>Options whose values are URLs that must not carry credentials (§4.3).</summary>
    private static readonly (string Fqcn, string Option)[] UrlOptions =
        [("ansible.builtin.get_url", "url"), ("ansible.builtin.git", "repo")];

    private static readonly Regex DictKeyRegex = new(DictKeyPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex UrlAuthorityRegex = new(
        "^([A-Za-z][A-Za-z0-9+.-]*)://([^/?#]*)",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    public static JsonObject Validate(ModuleDefinition module, JsonObject parameters, string prefix, Level1Errors errors)
    {
        var options = module.OptionsSchema;
        var denied = new HashSet<string>(module.DeniedOptions, StringComparer.Ordinal);
        var valid = new JsonObject();

        foreach (var (name, value) in parameters)
        {
            var key = $"{prefix}.{name}";

            // Recursive: a denied name is rejected as a key at any depth of the value, with its full key (#15).
            var nestedDenied = CheckNestedDenied(value, key, denied, errors);

            if (denied.Contains(name))
            {
                errors.Add(key, $"The option '{name}' is not allowed in APM.");
                continue;
            }

            if (options[name] is not JsonObject definition)
            {
                errors.Add(key, UnknownOptionMessage(options, name));
                continue;
            }

            var checkedValue = CheckOption(module.Fqcn, name, definition, value, key, denied, errors);
            if (checkedValue is not null && (!nestedDenied || checkedValue is JsonObject))
            {
                valid[name] = checkedValue;
            }
        }

        CheckRequired(options, parameters, prefix, errors);
        CheckConstraints(module.Constraints, parameters, prefix, errors);
        return valid;
    }

    /// <summary>The value to emit (a copy; a dict without its invalid entries), or <c>null</c> when the param is invalid.</summary>
    private static JsonNode? CheckOption(
        string fqcn,
        string name,
        JsonObject definition,
        JsonNode? value,
        string key,
        HashSet<string> denied,
        Level1Errors errors)
    {
        // §4.1: an option with suboptions is not rendered and any value is rejected as a whole.
        if (definition.ContainsKey("suboptions"))
        {
            errors.Add(key, $"The option '{name}' has suboptions, which APM does not support.");
            return null;
        }

        var type = StringOf(definition["type"]) ?? "str";
        if (ScalarTypes.Contains(type, StringComparer.Ordinal))
        {
            var message = CheckScalar(type, value) ?? CheckChoice(definition, value);
            if (message is null && value is JsonValue v && v.GetValueKind() == JsonValueKind.String
                && UrlOptions.Contains((fqcn, name)) && HasCredentials(v.GetValue<string>()))
            {
                message = "The URL must not contain credentials (user name or password).";
            }

            return Report(errors, key, message) ? null : value!.DeepClone();
        }

        if (type == "list")
        {
            return CheckList(name, definition, value, key, errors);
        }

        if (type == "dict")
        {
            return CheckDict(value, key, denied, errors);
        }

        errors.Add(key, $"The option '{name}' has type '{type}', which APM does not support.");
        return null;
    }

    private static JsonNode? CheckList(string name, JsonObject definition, JsonNode? value, string key, Level1Errors errors)
    {
        var elements = StringOf(definition["elements"]) ?? "str";
        if (!ScalarTypes.Contains(elements, StringComparer.Ordinal))
        {
            errors.Add(key, $"The option '{name}' is a list of '{elements}', which APM does not support.");
            return null;
        }

        if (value is not JsonArray array)
        {
            errors.Add(key, "The value must be a list.");
            return null;
        }

        var ok = true;
        for (var j = 0; j < array.Count; j++)
        {
            var message = CheckScalar(elements, array[j]) ?? CheckChoice(definition, array[j]);
            if (message is not null)
            {
                errors.Add(key, $"Element {j + 1}: {message}");
                ok = false;
            }
        }

        return ok ? array.DeepClone() : null;
    }

    /// <summary>§4.1: a JSON object with string values; keys match <see cref="DictKeyPattern"/>. Invalid entries are reported and dropped.</summary>
    private static JsonNode? CheckDict(JsonNode? value, string key, HashSet<string> denied, Level1Errors errors)
    {
        if (value is not JsonObject obj)
        {
            errors.Add(key, "The value must be an object with text values.");
            return null;
        }

        var result = new JsonObject();
        foreach (var (entryKey, entryValue) in obj)
        {
            if (denied.Contains(entryKey))
            {
                continue; // reported with its full key by CheckNestedDenied
            }

            string? message;
            if (entryKey.Length == 0 || entryKey[^1] == '\n' || !DictKeyRegex.IsMatch(entryKey))
            {
                message = $"The key '{entryKey}' is invalid: use 1–128 letters, digits, '.', '_' or '-'.";
            }
            else if (entryValue is not JsonValue v || v.GetValueKind() != JsonValueKind.String)
            {
                message = $"The value of '{entryKey}' must be text.";
            }
            else
            {
                message = TextRules.CheckValue(v.GetValue<string>()) is { } textError ? $"The value of '{entryKey}': {textError}" : null;
            }

            if (!Report(errors, key, message))
            {
                result[entryKey] = entryValue!.DeepClone();
            }
        }

        return result.Count > 0 ? result : null;
    }

    /// <summary>The type table of §4.1 for one scalar; <c>null</c> when the value matches.</summary>
    private static string? CheckScalar(string type, JsonNode? value)
    {
        var kind = value is JsonValue v ? v.GetValueKind() : JsonValueKind.Undefined;
        switch (type)
        {
            case "str" or "path" or "raw":
                return kind == JsonValueKind.String ? TextRules.CheckValue(value!.GetValue<string>()) : "The value must be text.";
            case "bool":
                return kind is JsonValueKind.True or JsonValueKind.False ? null : "The value must be true or false.";
            case "int":
                return kind == JsonValueKind.Number && Element(value!).TryGetInt64(out _)
                    ? null
                    : "The value must be a whole number (64-bit).";
            default: // float
                return kind == JsonValueKind.Number && Element(value!).TryGetDouble(out var d) && double.IsFinite(d)
                    ? null
                    : "The value must be a number.";
        }
    }

    private static string? CheckChoice(JsonObject definition, JsonNode? value)
    {
        if (definition["choices"] is not JsonArray { Count: > 0 } choices || choices.Any(c => JsonNode.DeepEquals(c, value)))
        {
            return null;
        }

        return $"Value must be one of: {string.Join(", ", choices.Select(Display))}.";
    }

    private static void CheckRequired(JsonObject options, JsonObject parameters, string prefix, Level1Errors errors)
    {
        foreach (var (name, definition) in options)
        {
            if (definition is JsonObject d && d["required"] is JsonValue r && r.GetValueKind() == JsonValueKind.True
                && !parameters.ContainsKey(name))
            {
                errors.Add($"{prefix}.{name}", $"The option '{name}' is required.");
            }
        }
    }

    /// <summary>The five constraint kinds of <c>ModuleConstraints</c>; "set" = present after normalization. The key is the first offending option.</summary>
    private static void CheckConstraints(JsonObject constraints, JsonObject parameters, string prefix, Level1Errors errors)
    {
        bool IsSet(string option) => parameters.ContainsKey(option);
        string Key(string option) => $"{prefix}.{option}";

        foreach (var group in Groups(constraints["mutuallyExclusive"]))
        {
            var set = group.Where(IsSet).ToList();
            if (set.Count > 1)
            {
                errors.Add(Key(set[0]), group.Count == 2
                    ? $"Set either '{group[0]}' or '{group[1]}', not both."
                    : $"Set only one of: {Quoted(group)}.");
            }
        }

        foreach (var group in Groups(constraints["requiredOneOf"]))
        {
            if (!group.Any(IsSet))
            {
                errors.Add(Key(group[0]), group.Count switch
                {
                    1 => $"The option '{group[0]}' is required.",
                    2 => $"Set either '{group[0]}' or '{group[1]}'.",
                    _ => $"Set one of: {Quoted(group)}.",
                });
            }
        }

        foreach (var group in Groups(constraints["requiredTogether"]))
        {
            var missing = group.Where(o => !IsSet(o)).ToList();
            if (missing.Count > 0 && missing.Count < group.Count)
            {
                errors.Add(Key(missing[0]), $"Set all of {Quoted(group)} or none of them.");
            }
        }

        if (constraints["requiredIf"] is JsonArray rules)
        {
            foreach (var rule in rules.OfType<JsonObject>())
            {
                var option = StringOf(rule["option"]);
                if (option is null || !parameters.TryGetPropertyValue(option, out var actual)
                    || !JsonNode.DeepEquals(actual, rule["value"]))
                {
                    continue;
                }

                foreach (var required in Strings(rule["requires"]).Where(o => !IsSet(o)))
                {
                    errors.Add(Key(required), $"The option '{required}' is required when '{option}' is {Display(rule["value"])}.");
                }
            }
        }

        if (constraints["requiredBy"] is JsonObject requiredBy)
        {
            foreach (var (option, list) in requiredBy)
            {
                if (!IsSet(option))
                {
                    continue;
                }

                foreach (var required in Strings(list).Where(o => !IsSet(o)))
                {
                    errors.Add(Key(required), $"The option '{required}' is required when '{option}' is set.");
                }
            }
        }
    }

    private static bool CheckNestedDenied(JsonNode? node, string path, HashSet<string> denied, Level1Errors errors)
    {
        var found = false;
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj)
                {
                    var childPath = $"{path}.{key}";
                    if (denied.Contains(key))
                    {
                        errors.Add(childPath, $"The option '{key}' is not allowed in APM.");
                        found = true;
                    }

                    found |= CheckNestedDenied(value, childPath, denied, errors);
                }

                break;
            case JsonArray array:
                for (var j = 0; j < array.Count; j++)
                {
                    found |= CheckNestedDenied(array[j], $"{path}[{j}]", denied, errors);
                }

                break;
        }

        return found;
    }

    /// <summary>
    /// ssh/git: no password (<c>user:pass@</c>; <c>ssh://git@host</c> is the normal form). Every other scheme (http,
    /// https, ftp, file, …): no userinfo at all – tokens are often sent as the user part. The scp-like form
    /// (<c>git@host:path</c>) has no scheme and is not checked.
    /// </summary>
    internal static bool HasCredentials(string url)
    {
        // Python's urlsplit (used by get_url) removes every ASCII tab and line break before parsing, so "ht\ttps://u:p@h"
        // still sends credentials; the check sees the URL the same way.
        var normalized = url.Replace("\t", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);
        var match = UrlAuthorityRegex.Match(normalized.TrimStart());
        if (!match.Success)
        {
            return false;
        }

        var authority = match.Groups[2].Value;
        var at = authority.LastIndexOf('@');
        if (at < 0)
        {
            return false;
        }

        return match.Groups[1].Value.ToLowerInvariant() switch
        {
            "ssh" or "git" => authority[..at].Contains(':', StringComparison.Ordinal),
            _ => true,
        };
    }

    private static string UnknownOptionMessage(JsonObject options, string name)
    {
        foreach (var (canonical, definition) in options)
        {
            if (definition is JsonObject d && Strings(d["aliases"]).Contains(name, StringComparer.Ordinal))
            {
                return $"'{name}' is an alias; use '{canonical}'.";
            }
        }

        return $"Unknown option '{name}'.";
    }

    private static bool Report(Level1Errors errors, string key, string? message)
    {
        if (message is null)
        {
            return false;
        }

        errors.Add(key, message);
        return true;
    }

    private static JsonElement Element(JsonNode value) => JsonSerializer.Deserialize<JsonElement>(value.ToJsonString());

    private static string? StringOf(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static List<string> Strings(JsonNode? node) =>
        node is JsonArray array ? array.Select(StringOf).OfType<string>().ToList() : [];

    private static IEnumerable<List<string>> Groups(JsonNode? node) =>
        node is JsonArray groups ? groups.Select(Strings).Where(g => g.Count > 0) : [];

    private static string Quoted(IEnumerable<string> options) => string.Join(", ", options.Select(o => $"'{o}'"));

    private static string Display(JsonNode? node) => StringOf(node) ?? node?.ToJsonString() ?? "null";
}
