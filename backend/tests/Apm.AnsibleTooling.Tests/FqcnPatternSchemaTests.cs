using System.Text.RegularExpressions;
using Apm.AnsibleTooling.ModuleDocs;

namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// The tooling validates FQCNs itself (it references no Domain project), so its regex must stay identical to the CHECK
/// <c>module_definitions_fqcn_format</c> of agent-docs/reference/schema.sql. Runs on the host and in CI; the tooling test
/// image does not contain the repository (build context ./backend), so there it is skipped.
/// </summary>
public sealed class FqcnPatternSchemaTests
{
    [Fact]
    public void Tooling_fqcn_pattern_equals_the_schema_check()
    {
        var schema = FindReferenceSchema();
        if (schema is null)
        {
            Assert.True(AnsibleEnvironment.Available, "agent-docs/reference/schema.sql not found above " + AppContext.BaseDirectory);
            Assert.Skip("Inside the tooling image the repository (agent-docs/reference/schema.sql) is not available.");
        }

        Assert.Equal(ModuleDocsRequestValidator.FqcnPattern, ExtractFqcnCheck(File.ReadAllText(schema)));
    }

    /// <summary>The regex literal of <c>CHECK (fqcn ~ '...')</c> following <c>module_definitions_fqcn_format</c>.</summary>
    internal static string ExtractFqcnCheck(string schemaSql)
    {
        var match = Regex.Match(schemaSql, @"module_definitions_fqcn_format\s+CHECK\s*\(\s*fqcn\s*~\s*'(?<regex>[^']+)'\s*\)");
        Assert.True(match.Success, "CHECK module_definitions_fqcn_format not found in schema.sql");
        return match.Groups["regex"].Value;
    }

    private static string? FindReferenceSchema()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                var path = Path.Combine(dir.FullName, "agent-docs", "reference", "schema.sql");
                return File.Exists(path) ? path : null;
            }
        }

        return null;
    }
}
