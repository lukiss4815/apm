namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// #7 on the host: the dictionary handed to CliWrap removes every inherited variable (value <c>null</c>) and sets exactly
/// the §7.2 variables plus PATH. The in-image test (ProcessRunnerTests) checks what a real process receives.
/// </summary>
public sealed class ToolProcessEnvironmentTests
{
    [Fact]
    public void Inherited_variables_are_removed_and_the_fixed_ones_set()
    {
        Environment.SetEnvironmentVariable("APM_LEAK_CANARY_HOST", "secret");
        try
        {
            var variables = ToolProcessEnvironment.Build("/work/request/home");

            Assert.True(variables.ContainsKey("APM_LEAK_CANARY_HOST"));
            Assert.Null(variables["APM_LEAK_CANARY_HOST"]);
            Assert.Equal("/work/request/home", variables["HOME"]);
            Assert.Equal("/etc/apm/ansible.cfg", variables["ANSIBLE_CONFIG"]);
            Assert.Equal("1", variables["ANSIBLE_NOCOLOR"]);
            Assert.Equal("0", variables["ANSIBLE_FORCE_COLOR"]);
            Assert.Equal("0", variables["PY_COLORS"]);
            Assert.Equal("C.UTF-8", variables["LANG"]);
            Assert.Equal(Environment.GetEnvironmentVariable("PATH"), variables["PATH"]);

            var kept = variables.Where(v => v.Value is not null).Select(v => v.Key.ToUpperInvariant()).Order(StringComparer.Ordinal);
            Assert.Equal(["ANSIBLE_CONFIG", "ANSIBLE_FORCE_COLOR", "ANSIBLE_NOCOLOR", "HOME", "LANG", "PATH", "PY_COLORS"], kept);
        }
        finally
        {
            Environment.SetEnvironmentVariable("APM_LEAK_CANARY_HOST", null);
        }
    }
}
