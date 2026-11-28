using System.Diagnostics;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// The real API process (not WebApplicationFactory): a startup failure is logged at Critical and the process exits
/// with code 1 instead of crashing with an unhandled exception.
/// </summary>
public sealed class ProcessStartupTests
{
    [Fact]
    public async Task Invalid_auth_configuration_exits_with_code_1_and_logs_the_reason()
    {
        var apiDll = Path.Combine(AppContext.BaseDirectory, "Apm.Api.dll");
        Assert.True(File.Exists(apiDll), $"{apiDll} not found");

        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", [apiDll])
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        start.Environment["ConnectionStrings__Apm"] = "Host=unused.invalid;Database=apm";
        start.Environment["Auth__Issuer"] = "http://localhost:8080/realms/apm";
        start.Environment["Auth__Audience"] = "apm-api";
        start.Environment["Auth__MetadataAddress"] = "http://keycloak:8080/realms/apm/.well-known/openid-configuration";
        start.Environment["Auth__RequireHttpsMetadata"] = "false";

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        var output = await stdout + await stderr;
        Assert.True(process.ExitCode == 1, $"Expected exit code 1 but got {process.ExitCode}. Output:\n{output}");
        Assert.Contains("crit:", output, StringComparison.Ordinal);
        Assert.Contains("APM API failed to start", output, StringComparison.Ordinal);
        Assert.Contains("Auth:RequireHttpsMetadata=false is allowed only in Development (environment is 'Production'", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled exception", output, StringComparison.Ordinal);
    }
}
