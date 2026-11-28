namespace Apm.Infrastructure.Tests;

// Smoke test and dependency rule from architecture.md §2.1: Apm.Infrastructure has no ASP.NET Core reference
// and does not depend on the API or the tooling service.
public class DependencyRuleTests
{
    [Fact]
    public void Infrastructure_does_not_reference_aspnetcore_api_or_tooling()
    {
        var references = typeof(DependencyInjection).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();

        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        Assert.DoesNotContain("Apm.Api", references);
        Assert.DoesNotContain("Apm.AnsibleTooling", references);
    }
}
