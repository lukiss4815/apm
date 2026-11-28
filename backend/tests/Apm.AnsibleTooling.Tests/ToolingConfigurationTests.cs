using Microsoft.Extensions.Configuration;

namespace Apm.AnsibleTooling.Tests;

public class ToolingConfigurationTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public void Process_timeout_must_be_positive(string value)
    {
        var configuration = Build(value);

        var ex = Assert.Throws<InvalidOperationException>(() => ToolingConfiguration.GetProcessTimeout(configuration));

        Assert.Contains(ToolingConfiguration.ProcessTimeoutSecondsKey, ex.Message, StringComparison.Ordinal);
        Assert.Contains("positive", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Process_timeout_uses_configured_value_or_default()
    {
        Assert.Equal(TimeSpan.FromSeconds(12), ToolingConfiguration.GetProcessTimeout(Build("12")));
        Assert.Equal(TimeSpan.FromSeconds(30), ToolingConfiguration.GetProcessTimeout(Build(null)));
    }

    private static IConfiguration Build(string? timeoutSeconds) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ToolingConfiguration.ProcessTimeoutSecondsKey] = timeoutSeconds })
            .Build();
}
