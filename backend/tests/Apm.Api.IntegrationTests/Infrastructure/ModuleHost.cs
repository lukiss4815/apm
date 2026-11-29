using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>
/// An API host on its own fresh database with its own writable copy of modules.json and its own tooling stub, for tests
/// that change the module catalog or the configuration.
/// </summary>
public sealed class ModuleHost : IAsyncDisposable
{
    private readonly string _directory;

    private ModuleHost(ApiFactory factory, string directory, string configPath)
    {
        Factory = factory;
        _directory = directory;
        ConfigPath = configPath;
    }

    public ApiFactory Factory { get; }
    public StubToolingHandler Tooling => Factory.Tooling;
    public string ConfigPath { get; }
    public string ConnectionString => Factory.ConnectionString;

    public static async Task<ModuleHost> StartAsync(
        PostgresContainerFixture postgres,
        IReadOnlyDictionary<string, string>? settings = null,
        Action<IServiceCollection>? configureServices = null,
        string? connectionString = null)
    {
        var directory = Directory.CreateTempSubdirectory("apm-api-modules-").FullName;
        var configPath = Path.Combine(directory, "modules.json");
        File.Copy(ApiFactory.CommittedModulesConfig, configPath);

        var all = new Dictionary<string, string>(settings ?? new Dictionary<string, string>()) { ["Modules:ConfigPath"] = configPath };
        var factory = new ApiFactory(connectionString ?? await postgres.CreateDatabaseAsync(), settings: all, configureServices: configureServices);
        _ = factory.Server; // start the host (migrations, seeding when enabled)
        return new ModuleHost(factory, directory, configPath);
    }

    public HttpClient As(string user) => Factory.CreateClientAs(user);

    /// <summary>Rewrites the configuration from the committed one, changed by <paramref name="change"/>.</summary>
    public void ChangeConfig(Action<JsonObject> change)
    {
        var config = JsonNode.Parse(File.ReadAllText(ApiFactory.CommittedModulesConfig))!.AsObject();
        change(config);
        File.WriteAllText(ConfigPath, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public void WriteConfigText(string text) => File.WriteAllText(ConfigPath, text);

    public static JsonObject Module(JsonObject config, string fqcn) =>
        config["modules"]!.AsArray().Single(m => m!["fqcn"]!.GetValue<string>() == fqcn)!.AsObject();

    public async Task<JsonObject> ImportAsync(string user = "admin")
    {
        using var client = As(user);
        using var response = await client.PostAsync("/api/v1/modules/import", content: null, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"import: {(int)response.StatusCode} {text}");
        return JsonNode.Parse(text)!.AsObject();
    }

    public async Task<HttpResponseMessage> PatchAsync(string fqcn, object body, string user = "admin")
    {
        using var client = As(user);
        return await client.PatchAsJsonAsync($"/api/v1/modules/{fqcn}", body, TestContext.Current.CancellationToken);
    }

    /// <summary>Everything an import could change: all catalog rows (incl. timestamps) and the audit log.</summary>
    public async Task<string> SnapshotAsync()
    {
        var rows = await Db.ScalarAsync<object>(ConnectionString, """
            SELECT coalesce(string_agg(concat_ws('|', fqcn, short_description, options_schema::text, constraints::text,
                   basic_options::text, denied_options::text, ansible_version, is_enabled::text, imported_at::text), E'\n' ORDER BY fqcn), '')
            FROM module_definitions
            """);
        var audit = await Db.ScalarAsync<long>(ConnectionString, "SELECT count(*) FROM audit_events");
        return $"{rows}\naudit={audit}";
    }

    public Task<long> CountAsync(string sql, params (string, object)[] parameters) => Db.ScalarAsync<long>(ConnectionString, sql, parameters);

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }
}
