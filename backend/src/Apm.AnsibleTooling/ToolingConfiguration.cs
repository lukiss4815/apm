namespace Apm.AnsibleTooling;

/// <summary>Reads and validates the tooling service settings (section <c>Tooling</c>).</summary>
public static class ToolingConfiguration
{
    public const string ProcessTimeoutSecondsKey = "Tooling:ProcessTimeoutSeconds";
    public const int DefaultProcessTimeoutSeconds = 30;

    public const string WorkRootKey = "Tooling:WorkRoot";
    public const string DefaultWorkRoot = "/work";

    public const string MaxConcurrentValidationsKey = "Tooling:MaxConcurrentValidations";
    public const int DefaultMaxConcurrentValidations = 2;

    public const string AnsibleLintConfigPathKey = "Tooling:AnsibleLintConfigPath";
    public const string DefaultAnsibleLintConfigPath = "/etc/apm/ansible-lint.yml";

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

    /// <summary>
    /// Settings of <c>POST /v1/validate</c> (§7.2): the work root (a tmpfs in the container; each request gets its own
    /// directory below it), the maximum number of concurrent validations and the ansible-lint configuration that is copied
    /// next to each playbook as <c>.ansible-lint</c>.
    /// </summary>
    public static ValidationSettings GetValidationSettings(IConfiguration configuration)
    {
        var workRoot = configuration.GetValue<string>(WorkRootKey);
        if (string.IsNullOrWhiteSpace(workRoot))
        {
            workRoot = DefaultWorkRoot;
        }

        if (!Path.IsPathRooted(workRoot))
        {
            throw new InvalidOperationException(
                $"Configuration '{WorkRootKey}' (environment variable Tooling__WorkRoot) must be an absolute path, but is '{workRoot}'.");
        }

        var maxConcurrent = configuration.GetValue(MaxConcurrentValidationsKey, DefaultMaxConcurrentValidations);
        if (maxConcurrent <= 0)
        {
            throw new InvalidOperationException(
                $"Configuration '{MaxConcurrentValidationsKey}' (environment variable Tooling__MaxConcurrentValidations) " +
                $"must be a positive number, but is {maxConcurrent}.");
        }

        var lintConfig = configuration.GetValue<string>(AnsibleLintConfigPathKey);
        if (string.IsNullOrWhiteSpace(lintConfig))
        {
            lintConfig = DefaultAnsibleLintConfigPath;
        }

        // Fail fast: without it every validation would fail (500) while /health still reports ok.
        if (!File.Exists(lintConfig))
        {
            throw new InvalidOperationException(
                $"Configuration '{AnsibleLintConfigPathKey}' (environment variable Tooling__AnsibleLintConfigPath) " +
                $"names a file that does not exist: '{lintConfig}'.");
        }

        return new ValidationSettings(Path.TrimEndingDirectorySeparator(workRoot), maxConcurrent, lintConfig);
    }
}

/// <summary>Validated settings of <c>POST /v1/validate</c>.</summary>
public sealed record ValidationSettings(string WorkRoot, int MaxConcurrentValidations, string AnsibleLintConfigPath);
