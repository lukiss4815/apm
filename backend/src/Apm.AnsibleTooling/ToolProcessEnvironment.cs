using System.Collections;
using Apm.AnsibleTooling.Validation;

namespace Apm.AnsibleTooling;

/// <summary>
/// Environment of every process started by the tooling service (ansible-integration.md §7.2): exactly the fixed
/// variables below plus <c>HOME</c> and <c>PATH</c>, nothing inherited from the container (<c>ASPNETCORE_*</c>, <c>DOTNET_*</c>,
/// <c>Tooling__*</c>, …). The container itself carries no secrets.
/// </summary>
internal static class ToolProcessEnvironment
{
    /// <summary>Used when the service itself has no <c>PATH</c> (never in the image).</summary>
    public const string FallbackPath = "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin";

    /// <summary><c>HOME</c> of a process that serves no request (the startup version probe): it does not exist.</summary>
    public const string NoHome = "/nonexistent";

    public static readonly IReadOnlyDictionary<string, string> Fixed = new Dictionary<string, string>
    {
        ["ANSIBLE_CONFIG"] = "/etc/apm/ansible.cfg",
        ["ANSIBLE_NOCOLOR"] = "1",
        ["ANSIBLE_FORCE_COLOR"] = "0",
        ["PY_COLORS"] = "0",
        ["LANG"] = "C.UTF-8",
    };

    /// <summary>
    /// The variables to hand to CliWrap's <c>WithEnvironmentVariables</c>. CliWrap only adds to or overrides the inherited
    /// environment, and removes a variable whose value is <c>null</c>; so every variable of the current process is mapped
    /// to <c>null</c> first, then the fixed values, <c>HOME</c> and <c>PATH</c> are set. Built on every call, so a variable set after
    /// startup is removed too.
    /// </summary>
    /// <param name="home">
    /// The <c>HOME</c> of the request (<see cref="WorkDirectory.HomeOf"/>): never shared between requests, because
    /// <c>~/.ansible</c> is a search path for plugins and the cache of ansible-lint (#32).
    /// </param>
    public static IReadOnlyDictionary<string, string?> Build(string home)
    {
        // Variable names are case-sensitive on Linux; on Windows (host tests) "Path" and "PATH" are the same variable.
        var variables = new Dictionary<string, string?>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            variables[(string)entry.Key] = null;
        }

        foreach (var (name, value) in Fixed)
        {
            variables[name] = value;
        }

        variables["HOME"] = home;
        var path = Environment.GetEnvironmentVariable("PATH");
        variables["PATH"] = string.IsNullOrEmpty(path) ? FallbackPath : path;
        return variables;
    }
}
