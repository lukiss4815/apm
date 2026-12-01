namespace Apm.Application.Features.Playbooks;

/// <summary><c>ValidationState</c> of a version (ansible-integration.md §6.5): computed, never stored.</summary>
public static class ValidationStateCalculator
{
    public const string NotRun = "NotRun";
    public const string Passed = "Passed";
    public const string Failed = "Failed";
    public const string Outdated = "Outdated";

    /// <summary>
    /// <paramref name="syntaxCheck"/> / <paramref name="lint"/> = the latest run per tool; <paramref name="currentHash"/>
    /// yields the hash of the current YAML (generated now for a Draft, frozen for the others) and is only called when a
    /// run exists. Rules evaluated in the order of §6.5.
    /// </summary>
    public static ValidationStateDto Compute(LatestRun? syntaxCheck, LatestRun? lint, Func<string> currentHash)
    {
        if (syntaxCheck is null && lint is null)
        {
            return new ValidationStateDto(NotRun, null);
        }

        var hash = currentHash();
        var checkedAt = new[] { syntaxCheck?.CreatedAt, lint?.CreatedAt }.Max();
        var syntaxCurrent = syntaxCheck is not null && string.Equals(syntaxCheck.YamlSha256, hash, StringComparison.Ordinal);
        var lintCurrent = lint is not null && string.Equals(lint.YamlSha256, hash, StringComparison.Ordinal);

        if (syntaxCurrent && syntaxCheck!.Success && lintCurrent && lint!.Success)
        {
            return new ValidationStateDto(Passed, checkedAt);
        }

        if (syntaxCurrent && (!syntaxCheck!.Success || (lintCurrent && !lint!.Success)))
        {
            return new ValidationStateDto(Failed, checkedAt);
        }

        return new ValidationStateDto(Outdated, checkedAt);
    }
}
