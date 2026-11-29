using Apm.AnsibleTooling.Contracts;
using Apm.AnsibleTooling.ModuleDocs;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// What reaches CliWrap for ansible-doc (ansible-integration.md §7.2): a fixed argument list, one element per FQCN, no
/// shell. Module names with spaces or shell characters are rejected before any process starts. Runs on the host and in CI.
/// </summary>
public sealed class ModuleDocsArgumentsTests
{
    [Fact]
    public void The_argument_list_is_dash_j_dash_t_module_then_one_element_per_fqcn()
    {
        Assert.Equal("ansible-doc", AnsibleDocRunner.Executable);
        Assert.Equal(
            ["-j", "-t", "module", "ansible.builtin.copy", "ansible.builtin.file"],
            AnsibleDocRunner.BuildArguments(["ansible.builtin.copy", "ansible.builtin.file"]));
    }

    public static TheoryData<string> HostileNames => new()
    {
        "ansible.builtin.co py",
        " ansible.builtin.copy",
        "ansible.builtin.copy ",
        "ansible.builtin.copy\t",
        "ansible.builtin.copy;id",
        "ansible.builtin.copy && id",
        "ansible.builtin.copy|id",
        "ansible.builtin.copy>/tmp/x",
        "$(id).builtin.copy",
        "`id`.builtin.copy",
        "ansible.builtin.'copy'",
        "ansible.builtin.\"copy\"",
        "ansible.builtin.copy*",
        "ansible.builtin.c?py",
        "~.builtin.copy",
        "-h",
        "--version.a.b",
        "ansible.builtin.copy\n",
        "ansible.builtin.copy\r\nid",
        "ansible.builtin.co\0py",
        "ansible.builtin.cópy",
    };

    [Theory]
    [MemberData(nameof(HostileNames))]
    public async Task A_name_with_spaces_or_shell_characters_is_400_before_any_process_starts(string hostile)
    {
        var runner = new ModuleDocsEndpointTests.CountingRunner(new(0, "{}", string.Empty, false, false, TimeSpan.Zero));

        // Next to a valid name: one bad entry rejects the whole request.
        var result = await ModuleDocsEndpoint.HandleAsync(
            new ModuleDocsRequest(["ansible.builtin.copy", hostile]),
            runner,
            new AnsibleVersions("2.22.0", "26.11.0"),
            NullLoggerFactory.Instance,
            TestContext.Current.CancellationToken);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(0, runner.Calls);
        Assert.False(ModuleDocsRequestValidator.IsValidFqcn(hostile));
    }
}
