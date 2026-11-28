namespace Apm.Infrastructure.Migrations.Sql;

/// <summary>Reads the SQL files embedded next to this class (functions, triggers – database.md §7).</summary>
internal static class EmbeddedSql
{
    public static string Read(string fileName)
    {
        var assembly = typeof(EmbeddedSql).Assembly;
        var resourceName = $"{typeof(EmbeddedSql).Namespace}.{fileName}";
        using var stream = assembly.GetManifestResourceStream(resourceName)
                           ?? throw new InvalidOperationException($"Embedded SQL resource '{resourceName}' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
