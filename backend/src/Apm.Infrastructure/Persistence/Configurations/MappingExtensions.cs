using System.Text.Json.Nodes;
using Apm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Apm.Infrastructure.Persistence.Configurations;

internal static class MappingExtensions
{
    /// <summary>
    /// Declares the column default of schema.sql (so manual SQL behaves like in the reference database) while EF always
    /// sends the property value. Without <c>ValueGeneratedNever</c> EF would omit CLR default values (e.g. <c>false</c>)
    /// on insert and the database default (e.g. <c>true</c>) would silently win.
    /// </summary>
    public static PropertyBuilder<T> HasSqlDefault<T>(this PropertyBuilder<T> property, string sql)
        => property.HasDefaultValueSql(sql).ValueGeneratedNever();

    /// <summary>Maps a <see cref="JsonObject"/> to <c>jsonb</c> with a converter and a comparer that detects changes.</summary>
    public static PropertyBuilder<JsonObject> IsJsonbObject(this PropertyBuilder<JsonObject> property)
        => property.HasColumnType("jsonb").HasConversion(JsonObjectConverter, JsonObjectComparer);

    /// <summary>Maps a <see cref="JsonArray"/> to <c>jsonb</c> with a converter and a comparer that detects changes.</summary>
    public static PropertyBuilder<JsonArray> IsJsonbArray(this PropertyBuilder<JsonArray> property)
        => property.HasColumnType("jsonb").HasConversion(JsonArrayConverter, JsonArrayComparer);

    private static readonly ValueConverter<JsonObject, string> JsonObjectConverter = new(
        v => v.ToJsonString(null),
        s => JsonNode.Parse(s, null, default)!.AsObject());

    private static readonly ValueComparer<JsonObject> JsonObjectComparer = new(
        (a, b) => JsonNode.DeepEquals(a, b),
        v => v.ToJsonString(null).GetHashCode(StringComparison.Ordinal),
        v => JsonNode.Parse(v.ToJsonString(null), null, default)!.AsObject());

    private static readonly ValueConverter<JsonArray, string> JsonArrayConverter = new(
        v => v.ToJsonString(null),
        s => JsonNode.Parse(s, null, default)!.AsArray());

    private static readonly ValueComparer<JsonArray> JsonArrayComparer = new(
        (a, b) => JsonNode.DeepEquals(a, b),
        v => v.ToJsonString(null).GetHashCode(StringComparison.Ordinal),
        v => JsonNode.Parse(v.ToJsonString(null), null, default)!.AsArray());

    /// <summary>
    /// Text values of <see cref="ValidationTool"/> as defined by <c>validation_runs_tool_valid</c>. Both directions map
    /// every value explicitly and throw on anything else, so an unknown stored value is never misread as another tool.
    /// </summary>
    public static readonly ValueConverter<ValidationTool, string> ValidationToolConverter = new(
        v => ValidationToolToText(v),
        s => ValidationToolFromText(s));

    internal static string ValidationToolToText(ValidationTool tool) => tool switch
    {
        ValidationTool.SyntaxCheck => "syntax-check",
        ValidationTool.AnsibleLint => "ansible-lint",
        _ => throw new InvalidOperationException($"Unknown validation tool '{tool}'."),
    };

    internal static ValidationTool ValidationToolFromText(string text) => text switch
    {
        "syntax-check" => ValidationTool.SyntaxCheck,
        "ansible-lint" => ValidationTool.AnsibleLint,
        _ => throw new InvalidOperationException($"Unknown validation_runs.tool value '{text}'."),
    };
}
