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

    // Finding 3: a missing ansible-lint configuration fails at startup, not on the first validation.
    [Fact]
    public void A_missing_ansible_lint_configuration_fails_at_startup()
    {
        var missing = Path.Combine(Path.GetTempPath(), "apm-no-such-" + Guid.NewGuid().ToString("N"), "ansible-lint.yml");

        var ex = Assert.Throws<InvalidOperationException>(() => ToolingConfiguration.GetValidationSettings(BuildValidation(missing)));

        Assert.Contains(ToolingConfiguration.AnsibleLintConfigPathKey, ex.Message, StringComparison.Ordinal);
        Assert.Contains(missing, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validation_settings_with_an_existing_ansible_lint_configuration()
    {
        var file = Path.GetTempFileName();
        try
        {
            var settings = ToolingConfiguration.GetValidationSettings(BuildValidation(file));

            Assert.Equal(new ValidationSettings("/work", 2, file), settings);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static IConfiguration BuildValidation(string lintConfigPath) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ToolingConfiguration.AnsibleLintConfigPathKey] = lintConfigPath })
            .Build();

    private static IConfiguration Build(string? timeoutSeconds) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ToolingConfiguration.ProcessTimeoutSecondsKey] = timeoutSeconds })
            .Build();
}
