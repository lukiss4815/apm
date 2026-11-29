using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// The startup version probe and <c>GET /health</c> (ansible-integration.md §7.1): the versions are read once from the
/// installed Python distributions, and every failure throws – so the service never starts with guessed versions.
/// </summary>
public sealed class AnsibleVersionProbeTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public void Valid_output_is_parsed()
    {
        var versions = AnsibleVersionProbe.Parse("""{"core": "2.22.0", "lint": "26.11.0"}""" + "\n");

        Assert.Equal(new AnsibleVersions("2.22.0", "26.11.0"), versions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("2")]
    [InlineData("""{"core": "2.22.0", "lint": ["26.11.0"]}""")]
    [InlineData("{}")]
    [InlineData("""{"core": "2.22.0"}""")]
    [InlineData("""{"lint": "26.11.0"}""")]
    [InlineData("""{"core": "", "lint": "26.11.0"}""")]
    [InlineData("""{"core": "2.22.0", "lint": " "}""")]
    [InlineData("""{"core": null, "lint": "26.11.0"}""")]
    [InlineData("""{"core": 2.22, "lint": "26.11.0"}""")]
    public void Invalid_or_empty_output_throws_with_the_output_in_the_message(string output)
    {
        var error = Assert.Throws<InvalidOperationException>(() => AnsibleVersionProbe.Parse(output));

        // Every shape (not JSON, an array, a number, a non-string or blank version) gets the same diagnostic.
        Assert.Equal($"Ansible version probe returned invalid output: {output.Trim()}", error.Message);
    }

    [Fact]
    public async Task A_missing_executable_throws()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AnsibleVersionProbe.ReadAsync("apm-no-such-executable", [], Timeout, TestContext.Current.CancellationToken));

        Assert.Contains("apm-no-such-executable", error.ToString(), StringComparison.Ordinal);
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task A_non_zero_exit_throws_with_the_exit_code()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AnsibleVersionProbe.ReadAsync("python3", ["-I", "-c", "import sys; sys.stderr.write('boom'); sys.exit(3)"], Timeout, TestContext.Current.CancellationToken));

        Assert.Equal("Ansible version probe exited with code 3: boom", error.Message);
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task A_probe_over_the_timeout_throws()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AnsibleVersionProbe.ReadAsync("python3", ["-I", "-c", "import time; time.sleep(30)"], TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));

        Assert.Equal("Ansible version probe timed out after 1 s.", error.Message);
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task Unparsable_probe_output_throws()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AnsibleVersionProbe.ReadAsync("python3", ["-I", "-c", "print('2.22.0')"], Timeout, TestContext.Current.CancellationToken));

        Assert.StartsWith("Ansible version probe returned invalid output", error.Message, StringComparison.Ordinal);
    }

    [Fact(SkipUnless = nameof(AnsibleEnvironment.Available), SkipType = typeof(AnsibleEnvironment), Skip = AnsibleEnvironment.SkipReason)]
    public async Task Health_returns_ok_and_the_installed_versions()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("ok", body.RootElement.GetProperty("status").GetString());

        // The pins of backend/src/Apm.AnsibleTooling/requirements.txt (ansible-integration.md §2; update with the pins).
        Assert.Equal("2.22.0", body.RootElement.GetProperty("ansibleCore").GetString());
        Assert.Equal("26.11.0", body.RootElement.GetProperty("ansibleLint").GetString());

        // Exactly what the probe reads from the installed distributions.
        var probed = await AnsibleVersionProbe.ReadAsync(Timeout, TestContext.Current.CancellationToken);
        Assert.Equal(probed.AnsibleCore, body.RootElement.GetProperty("ansibleCore").GetString());
        Assert.Equal(probed.AnsibleLint, body.RootElement.GetProperty("ansibleLint").GetString());
    }
}
