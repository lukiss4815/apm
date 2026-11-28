using System.Reflection;

namespace Apm.Domain.Tests;

// Smoke test and dependency rule from architecture.md §2.1: Apm.Domain references nothing.
public class DependencyRuleTests
{
    [Fact]
    public void Domain_does_not_reference_other_apm_projects()
    {
        var references = Assembly.Load("Apm.Domain").GetReferencedAssemblies().Select(a => a.Name);

        Assert.DoesNotContain(references, name => name is not null && name.StartsWith("Apm.", StringComparison.Ordinal));
    }
}
