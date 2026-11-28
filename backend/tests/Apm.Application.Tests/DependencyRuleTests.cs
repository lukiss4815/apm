using System.Reflection;

namespace Apm.Application.Tests;

// Smoke test and dependency rule from architecture.md §2.1: Apm.Application references only Apm.Domain.
public class DependencyRuleTests
{
    [Fact]
    public void Application_references_no_apm_project_except_domain()
    {
        var references = Assembly.Load("Apm.Application").GetReferencedAssemblies().Select(a => a.Name);

        Assert.DoesNotContain(
            references,
            name => name is not null && name.StartsWith("Apm.", StringComparison.Ordinal) && name != "Apm.Domain");
    }
}
