namespace Apm.AnsibleTooling;

/// <summary>Reads and validates the tooling service settings (section <c>Tooling</c>).</summary>
public static class ToolingConfiguration
{
    public const string ProcessTimeoutSecondsKey = "Tooling:ProcessTimeoutSeconds";
    public const int DefaultProcessTimeoutSeconds = 30;

    /// <summary>Timeout for one Ansible process (ansible-integration.md §7.2). Must be a positive number of seconds.</summary>
    public static TimeSpan GetProcessTimeout(IConfiguration configuration)
    {
        var seconds = configuration.GetValue(ProcessTimeoutSecondsKey, DefaultProcessTimeoutSeconds);
        if (seconds <= 0)
        {
            throw new InvalidOperationException(
                $"Configuration '{ProcessTimeoutSecondsKey}' (environment variable Tooling__ProcessTimeoutSeconds) " +
                $"must be a positive number of seconds, but is {seconds}.");
        }

        return TimeSpan.FromSeconds(seconds);
    }
}
