namespace Apm.AnsibleTooling;

/// <summary>
/// Environment passed to every process started by the tooling service (ansible-integration.md §7.2).
/// The container itself carries no secrets.
/// </summary>
internal static class ToolProcessEnvironment
{
    public static readonly IReadOnlyDictionary<string, string?> Variables = new Dictionary<string, string?>
    {
        ["HOME"] = "/tmp/home",
        ["ANSIBLE_CONFIG"] = "/etc/apm/ansible.cfg",
        ["ANSIBLE_NOCOLOR"] = "1",
        ["ANSIBLE_FORCE_COLOR"] = "0",
        ["PY_COLORS"] = "0",
        ["LANG"] = "C.UTF-8",
    };
}
