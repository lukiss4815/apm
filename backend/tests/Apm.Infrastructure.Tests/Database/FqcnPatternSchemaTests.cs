using System.Text.RegularExpressions;
using Apm.Domain;

namespace Apm.Infrastructure.Tests.Database;

/// <summary>
/// <see cref="ModuleFqcn.Pattern"/> must stay identical to the CHECK <c>module_definitions_fqcn_format</c> of
/// agent-docs/reference/schema.sql (the tooling's own copy is checked in Apm.AnsibleTooling.Tests).
/// </summary>
public sealed class FqcnPatternSchemaTests
{
    [Fact]
    public void Domain_fqcn_pattern_equals_the_schema_check()
    {
        var schema = File.ReadAllText(RepositoryPaths.ReferenceSchema);
        var match = Regex.Match(schema, @"module_definitions_fqcn_format\s+CHECK\s*\(\s*fqcn\s*~\s*'(?<regex>[^']+)'\s*\)");

        Assert.True(match.Success, "CHECK module_definitions_fqcn_format not found in schema.sql");
        Assert.Equal(ModuleFqcn.Pattern, match.Groups["regex"].Value);
    }
}
