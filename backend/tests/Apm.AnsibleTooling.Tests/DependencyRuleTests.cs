namespace Apm.AnsibleTooling.Tests;

// Smoke test and dependency rule from architecture.md §2.1: the tooling service references
// no APM project except Apm.AnsibleTooling.Contracts.
public class DependencyRuleTests
{
    [Fact]
    public void Tooling_references_no_apm_project_except_contracts()
    {
        var references = typeof(AnsibleVersionProbe).Assembly.GetReferencedAssemblies().Select(a => a.Name);

        Assert.DoesNotContain(
            references,
            name => name is not null && name.StartsWith("Apm.", StringComparison.Ordinal) && name != "Apm.AnsibleTooling.Contracts");
    }
}
