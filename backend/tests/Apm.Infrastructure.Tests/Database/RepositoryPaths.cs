namespace Apm.Infrastructure.Tests.Database;

/// <summary>Locates files of the repository (no copies under backend/, database.md §7).</summary>
public static class RepositoryPaths
{
    /// <summary>First directory above the test assembly that contains AGENTS.md.</summary>
    public static string Root { get; } = FindRoot();

    public static string ReferenceSchema => Path.Combine(Root, "agent-docs", "reference", "schema.sql");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (directory with AGENTS.md) not found above " + AppContext.BaseDirectory);
    }
}
