using Apm.AnsibleTooling.Contracts;
using Apm.AnsibleTooling.ModuleDocs;
using Apm.AnsibleTooling.Processes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;

namespace Apm.AnsibleTooling.Tests;

/// <summary>Endpoint logic with a counting fake runner (no Ansible needed): validation happens before any process starts.</summary>
public sealed class ModuleDocsEndpointTests
{
    private static readonly AnsibleVersions Versions = new("2.22.0", "26.11.0");

    public static TheoryData<string[]> InvalidRequests => new()
    {
        Array.Empty<string>(),
        new[] { "copy" },
        new[] { "ansible.builtin" },
        new[] { "Ansible.Builtin.Copy" },
        new[] { "-x.y.z" },
        new[] { "ansible.builtin.copy\n" },
        new[] { "ansible.builtin.copy; rm -rf /" },
        new[] { "ansible.builtin.copy", "ansible.builtin.copy" },
        Enumerable.Range(0, 101).Select(i => $"a.b.m{i}").ToArray(),
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Invalid_request_is_400_and_starts_no_process(string[] modules)
    {
        var runner = new CountingRunner(Ok("{}"));

        var result = await ModuleDocsEndpoint.HandleAsync(
            new ModuleDocsRequest(modules), runner, Versions, NullLoggerFactory.Instance, TestContext.Current.CancellationToken);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Request_without_modules_is_400_and_starts_no_process()
    {
        var runner = new CountingRunner(Ok("{}"));

        var result = await ModuleDocsEndpoint.HandleAsync(
            new ModuleDocsRequest(null), runner, Versions, NullLoggerFactory.Instance, TestContext.Current.CancellationToken);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task One_hundred_distinct_modules_are_accepted()
    {
        var modules = Enumerable.Range(0, 100).Select(i => $"a.b.m{i}").ToArray();
        var runner = new CountingRunner(Ok("{}"));

        var result = await ModuleDocsEndpoint.HandleAsync(
            new ModuleDocsRequest(modules), runner, Versions, NullLoggerFactory.Instance, TestContext.Current.CancellationToken);

        var ok = Assert.IsType<Ok<ModuleDocsResponse>>(result);
        Assert.Equal(1, runner.Calls);
        Assert.Equal(modules, ok.Value!.Missing);
    }

    [Fact]
    public async Task Only_the_doc_object_is_returned_and_absent_keys_are_missing()
    {
        const string output = """
            {"ansible.builtin.copy": {"doc": {"short_description": "Copy", "options": {}},
                                      "examples": "x", "metadata": {}, "return": {}}}
            """;

        var result = await Run(Ok(output), "ansible.builtin.copy", "ansible.builtin.nope");

        var body = Assert.IsType<Ok<ModuleDocsResponse>>(result).Value!;
        Assert.Equal("2.22.0", body.AnsibleCore);
        Assert.Equal(["ansible.builtin.nope"], body.Missing);
        var doc = Assert.Single(body.Docs);
        Assert.Equal("ansible.builtin.copy", doc.Key);
        Assert.Equal(["short_description", "options"], doc.Value.EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"ansible.builtin.copy": {"examples": "x"}}""")]
    [InlineData("""{"ansible.builtin.copy": {"doc": "text"}}""")]
    public async Task Unexpected_output_is_500(string output)
    {
        var result = await Run(Ok(output), "ansible.builtin.copy");

        Assert.Equal(StatusCodes.Status500InternalServerError, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Non_zero_exit_is_500()
    {
        var result = await Run(new ProcessResult(1, "{}", "boom", false, false, TimeSpan.Zero), "ansible.builtin.copy");

        Assert.Equal(StatusCodes.Status500InternalServerError, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Output_over_the_cap_is_500_never_a_partial_parse()
    {
        var result = await Run(new ProcessResult(0, "{}", string.Empty, false, true, TimeSpan.Zero), "ansible.builtin.copy");

        Assert.Equal(StatusCodes.Status500InternalServerError, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Timeout_is_504()
    {
        var result = await Run(new ProcessResult(-1, string.Empty, string.Empty, true, false, TimeSpan.FromSeconds(30)), "ansible.builtin.copy");

        Assert.Equal(StatusCodes.Status504GatewayTimeout, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    private static Task<IResult> Run(ProcessResult processResult, params string[] modules) =>
        ModuleDocsEndpoint.HandleAsync(
            new ModuleDocsRequest(modules), new CountingRunner(processResult), Versions, NullLoggerFactory.Instance,
            TestContext.Current.CancellationToken);

    private static ProcessResult Ok(string stdout) => new(0, stdout, string.Empty, false, false, TimeSpan.Zero);

    internal sealed class CountingRunner(ProcessResult result) : IAnsibleDocRunner
    {
        public int Calls { get; private set; }

        public Task<ProcessResult> RunAsync(IReadOnlyList<string> fqcns, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }
}
