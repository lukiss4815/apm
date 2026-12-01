using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apm.Api.IntegrationTests.Infrastructure;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// Module catalog: import (B2 acceptance 1–4), list, detail, settings. The tooling is <see cref="StubToolingHandler"/>
/// serving the recorded ansible-doc 2.22.0 fixture behind the real tooling client. Every test has its own host and database.
/// </summary>
public sealed class ModulesTests(PostgresContainerFixture postgres)
{
    private const string AdminId = "(SELECT user_id FROM user_identities WHERE subject = 'sub-admin')";

    private static Dictionary<string, string[]> Errors(JsonElement problem)
        => problem.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;

    private static async Task<JsonNode> GetJsonAsync(ModuleHost host, string url, string user = "author")
    {
        using var client = host.As(user);
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<HttpResponseMessage> PostImportAsync(ModuleHost host, string user = "admin")
    {
        using var client = host.As(user);
        return await client.PostAsync("/api/v1/modules/import", content: null, TestContext.Current.CancellationToken);
    }

    // ---------------------------------------------------------------- acceptance 1

    [Theory]
    [InlineData("a%00b")] // NUL: PostgreSQL rejects it in a text parameter (500 before the fix)
    [InlineData("a%0Ab")]
    public async Task Search_with_control_characters_is_400_not_a_500(string search)
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        using var client = host.As("author");

        using var response = await client.GetAsync($"/api/v1/modules?search={search}", TestContext.Current.CancellationToken);

        Assert.Equal(["search"], Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
    }

    [Fact]
    public async Task Import_returns_21_and_2_22_0_stores_21_enabled_modules_and_writes_one_audit_event()
    {
        await using var host = await ModuleHost.StartAsync(postgres);

        var result = await host.ImportAsync();

        Assert.Equal("""{"imported":21,"ansibleCore":"2.22.0"}""", result.ToJsonString());
        Assert.Equal(1, host.Tooling.Calls);
        Assert.Equal(21L, await host.CountAsync("SELECT count(*) FROM module_definitions WHERE is_enabled AND ansible_version = '2.22.0'"));
        Assert.Equal(1L, await host.CountAsync($"""
            SELECT count(*) FROM audit_events
            WHERE action = 'module.imported' AND entity_type = 'module' AND entity_id = '*' AND actor_id = {AdminId}
              AND details = '{"{"}"imported": 21, "ansibleCore": "2.22.0"{"}"}'::jsonb
            """));
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM audit_events"));
    }

    [Fact]
    public async Task A_second_import_keeps_is_enabled_values()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();
        using (var patch = await host.PatchAsync("ansible.builtin.copy", new { isEnabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        }

        var result = await host.ImportAsync();

        Assert.Equal(21, result["imported"]!.GetValue<int>());
        Assert.Equal(0L, await host.CountAsync("SELECT count(*) FROM module_definitions WHERE fqcn = 'ansible.builtin.copy' AND is_enabled"));
        Assert.Equal(20L, await host.CountAsync("SELECT count(*) FROM module_definitions WHERE is_enabled"));
        Assert.Equal(2L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'module.imported'"));
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'module.disabled'"));
    }

    // ---------------------------------------------------------------- acceptance 2

    [Fact]
    public async Task Normalized_definitions_file_state_choices_command_without_free_form_copy_constraints()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();

        var file = await GetJsonAsync(host, "/api/v1/modules/ansible.builtin.file");
        var state = file["options"]!["state"]!;
        Assert.IsType<JsonArray>(state["choices"]);
        Assert.Equal(["absent", "directory", "file", "hard", "link", "touch"], state["choices"]!.AsArray().Select(c => c!.GetValue<string>()).Order());
        Assert.IsType<JsonObject>(state["choiceDescriptions"]);
        // The choices list keeps the ansible-doc order; jsonb does not keep the key order of choiceDescriptions (an object).
        Assert.Equal(state["choices"]!.AsArray().Select(c => c!.GetValue<string>()).Order(), state["choiceDescriptions"]!.AsObject().Select(d => d.Key).Order());

        var command = await GetJsonAsync(host, "/api/v1/modules/ansible.builtin.command");
        Assert.False(command["options"]!.AsObject().ContainsKey("free_form"));
        Assert.True(command["options"]!.AsObject().ContainsKey("cmd"));
        Assert.Equal("""["free_form"]""", command["deniedOptions"]!.ToJsonString());

        var copy = await GetJsonAsync(host, "/api/v1/modules/ansible.builtin.copy");
        Assert.Equal("""{"mutuallyExclusive":[["content","src"]],"requiredOneOf":[["content","src"]]}""", Canonical(copy["constraints"]!));
        Assert.Equal(
            ["fqcn", "shortDescription", "ansibleVersion", "isEnabled", "basicOptions", "deniedOptions", "options", "constraints"],
            copy.AsObject().Select(p => p.Key));
        Assert.Equal("""["content","src","dest","owner","group","mode"]""", copy["basicOptions"]!.ToJsonString());
        Assert.Equal("2.22.0", copy["ansibleVersion"]!.GetValue<string>());
    }

    [Fact]
    public async Task Normalization_details_denied_removed_null_default_kept_missing_type_str_whitelist_only()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();

        var getUrl = (await GetJsonAsync(host, "/api/v1/modules/ansible.builtin.get_url"))["options"]!.AsObject();
        Assert.False(getUrl.ContainsKey("headers"));
        Assert.False(getUrl.ContainsKey("url_password"));

        var policy = (await GetJsonAsync(host, "/api/v1/modules/ansible.builtin.apt"))["options"]!["policy_rc_d"]!.AsObject();
        Assert.True(policy.TryGetPropertyValue("default", out var defaultValue));
        Assert.Null(defaultValue);

        var package = await GetJsonAsync(host, "/api/v1/modules/ansible.builtin.package");
        Assert.Equal("str", package["options"]!["name"]!["type"]!.GetValue<string>());

        var allowed = new[] { "type", "elements", "required", "default", "choices", "choiceDescriptions", "aliases", "description", "suboptions" };
        foreach (var fqcn in StubToolingHandler.FixtureModules)
        {
            var options = (await GetJsonAsync(host, $"/api/v1/modules/{fqcn}"))["options"]!.AsObject();
            Assert.All(options, o => Assert.All(o.Value!.AsObject(), k => Assert.Contains(k.Key, allowed)));
        }

        var dnf = await GetJsonAsync(host, "/api/v1/modules/ansible.builtin.dnf");
        Assert.Equal("Manages packages with the I(dnf) package manager", dnf["shortDescription"]!.GetValue<string>());
        Assert.Equal("{}", (await GetJsonAsync(host, "/api/v1/modules/ansible.builtin.file"))["constraints"]!.ToJsonString());
    }

    // ---------------------------------------------------------------- acceptance 3

    public static TheoryData<string> MismatchedConfigs => new()
    {
        "unknown basic option",
        "unknown denied option",
        "unknown constraint option",
        "alias instead of canonical name",
        "unknown module",
        "other ansibleCore in config",
    };

    [Theory]
    [MemberData(nameof(MismatchedConfigs))]
    public async Task A_config_that_does_not_match_ansible_fails_409_and_leaves_the_catalog_unchanged(string mismatch)
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();
        var before = await host.SnapshotAsync();

        host.ChangeConfig(config =>
        {
            switch (mismatch)
            {
                case "unknown basic option":
                    ModuleHost.Module(config, "ansible.builtin.copy")["basicOptions"]!.AsArray().Add("does_not_exist");
                    break;
                case "unknown denied option":
                    ModuleHost.Module(config, "ansible.builtin.debug")["deniedOptions"]!.AsArray().Add("does_not_exist");
                    break;
                case "unknown constraint option":
                    ModuleHost.Module(config, "ansible.builtin.copy")["constraints"]!["mutuallyExclusive"]!.AsArray().Add(new JsonArray("content", "nope"));
                    break;
                case "alias instead of canonical name":
                    // apt documents "name" with the alias "package" (ansible-integration.md §3.2); aliases do not count.
                    ModuleHost.Module(config, "ansible.builtin.apt")["basicOptions"] = new JsonArray("package");
                    break;
                case "unknown module":
                    config["modules"]!.AsArray().Add(new JsonObject { ["fqcn"] = "ansible.builtin.does_not_exist", ["basicOptions"] = new JsonArray(), ["deniedOptions"] = new JsonArray() });
                    break;
                case "other ansibleCore in config":
                    config["ansibleCore"] = "2.23.0";
                    break;
            }
        });

        using var response = await PostImportAsync(host);

        var problem = await Problem.AssertAsync(response, 409, "module_import_failed");
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("detail").GetString()));
        Assert.Equal(2, host.Tooling.Calls);
        Assert.Equal(before, await host.SnapshotAsync());
    }

    [Fact]
    public async Task Tooling_reporting_another_ansible_core_fails_409_and_changes_nothing()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        host.Tooling.AnsibleCore = "2.23.0";

        using var response = await PostImportAsync(host);

        var problem = await Problem.AssertAsync(response, 409, "module_import_failed");
        Assert.Contains("2.23.0", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal("\naudit=0", await host.SnapshotAsync());
    }

    public static TheoryData<string, string> InvalidConfigs => new()
    {
        { "missing file", "The module catalog configuration was not found." },
        { "unparsable", "The module catalog configuration is not valid JSON or has values of the wrong type." },
        { "empty modules", "The module catalog configuration is invalid: 'modules' is empty." },
        { "no ansibleCore", "The module catalog configuration is invalid: 'ansibleCore' is not set." },
        { "bad fqcn", "The module catalog configuration is invalid: Module entry 1 has an invalid FQCN." },
        { "duplicate fqcn", "The module catalog configuration is invalid: Module 'ansible.builtin.copy' is listed more than once." },
        { "basic and denied", "The module catalog configuration is invalid: Module 'ansible.builtin.command': option 'cmd' is both basic and denied." },
        { "unknown constraint", "The module catalog configuration is invalid: Module 'ansible.builtin.copy': unknown constraint 'exclusive'." },
        { "more than 100 modules", "The module catalog configuration is invalid: 'modules' has 101 entries; at most 100 are supported." },
    };

    [Theory]
    [MemberData(nameof(InvalidConfigs))]
    public async Task An_invalid_config_fails_409_before_the_tooling_is_called(string invalid, string detail)
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();
        var before = await host.SnapshotAsync();

        switch (invalid)
        {
            case "missing file":
                File.Delete(host.ConfigPath);
                break;
            case "unparsable":
                host.WriteConfigText("{ \"ansibleCore\": \"2.22.0\", ");
                break;
            default:
                host.ChangeConfig(config =>
                {
                    var modules = config["modules"]!.AsArray();
                    switch (invalid)
                    {
                        case "empty modules": modules.Clear(); break;
                        case "no ansibleCore": config.Remove("ansibleCore"); break;
                        case "bad fqcn": modules[0]!["fqcn"] = "package"; break;
                        case "duplicate fqcn": modules.Add(ModuleHost.Module(config, "ansible.builtin.copy").DeepClone()); break;
                        case "basic and denied": ModuleHost.Module(config, "ansible.builtin.command")["deniedOptions"]!.AsArray().Add("cmd"); break;
                        case "unknown constraint": ModuleHost.Module(config, "ansible.builtin.copy")["constraints"]!["exclusive"] = new JsonArray(); break;
                        case "more than 100 modules":
                            for (var i = modules.Count; i < 101; i++)
                            {
                                modules.Add(new JsonObject { ["fqcn"] = $"ansible.builtin.extra_{i}", ["basicOptions"] = new JsonArray(), ["deniedOptions"] = new JsonArray() });
                            }

                            break;
                    }
                });
                break;
        }

        using var response = await PostImportAsync(host);

        var problem = await Problem.AssertAsync(response, 409, "module_import_failed");
        Assert.Equal(detail, problem.GetProperty("detail").GetString());
        Assert.DoesNotContain(Path.GetDirectoryName(host.ConfigPath)!, problem.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, host.Tooling.Calls); // only the first, successful import
        Assert.Equal(before, await host.SnapshotAsync());
    }

    // ---------------------------------------------------------------- tooling failures

    [Theory]
    [InlineData("500", 503, "ansible_service_unavailable")]
    [InlineData("503", 503, "ansible_service_unavailable")]
    [InlineData("504", 503, "ansible_service_timeout")]
    [InlineData("unreachable", 503, "ansible_service_unavailable")]
    [InlineData("400", 500, "internal_error")]
    public async Task Tooling_failures_map_to_their_codes_and_change_nothing(string failure, int status, string code)
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();
        var before = await host.SnapshotAsync();
        if (failure == "unreachable")
        {
            host.Tooling.Unreachable = true;
        }
        else
        {
            host.Tooling.FailWith = (HttpStatusCode)int.Parse(failure, System.Globalization.CultureInfo.InvariantCulture);
        }

        using var response = await PostImportAsync(host);

        await Problem.AssertAsync(response, status, code);
        if (status == 503)
        {
            Assert.Equal("10", response.Headers.GetValues("Retry-After").Single());
        }

        Assert.Equal(before, await host.SnapshotAsync());
    }

    // ---------------------------------------------------------------- removed modules, concurrency

    [Fact]
    public async Task A_module_removed_from_the_config_is_disabled_not_deleted_with_one_event_only_if_it_was_enabled()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();
        using (var patch = await host.PatchAsync("ansible.builtin.dnf", new { isEnabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        }

        host.ChangeConfig(config =>
        {
            var modules = config["modules"]!.AsArray();
            modules.Remove(ModuleHost.Module(config, "ansible.builtin.debug"));
            modules.Remove(ModuleHost.Module(config, "ansible.builtin.dnf"));
        });

        var result = await host.ImportAsync();

        Assert.Equal(19, result["imported"]!.GetValue<int>());
        Assert.Equal(21L, await host.CountAsync("SELECT count(*) FROM module_definitions"));
        Assert.Equal(2L, await host.CountAsync("SELECT count(*) FROM module_definitions WHERE NOT is_enabled AND fqcn IN ('ansible.builtin.debug', 'ansible.builtin.dnf')"));
        Assert.Equal(1L, await host.CountAsync($"""
            SELECT count(*) FROM audit_events
            WHERE action = 'module.disabled' AND entity_id = 'ansible.builtin.debug' AND actor_id = {AdminId} AND details = '{"{"}{"}"}'::jsonb
            """));
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'module.disabled' AND entity_id = 'ansible.builtin.dnf'"));
        Assert.Equal(1L, await host.CountAsync(
            "SELECT count(*) FROM audit_events WHERE action = 'module.imported' AND details = '{\"imported\": 19, \"ansibleCore\": \"2.22.0\"}'::jsonb"));
    }

    [Fact]
    public async Task Concurrent_imports_run_one_after_the_other_and_all_succeed()
    {
        await using var host = await ModuleHost.StartAsync(postgres);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => host.ImportAsync()));

        Assert.All(results, r => Assert.Equal(21, r["imported"]!.GetValue<int>()));
        Assert.Equal(21L, await host.CountAsync("SELECT count(*) FROM module_definitions"));
        Assert.Equal(4L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'module.imported'"));
    }

    // ---------------------------------------------------------------- acceptance 4 (modules part)

    [Theory]
    [InlineData("author")]
    [InlineData("reviewer")]
    [InlineData("lead")]
    public async Task Non_admin_cannot_import_or_patch_403(string user)
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();

        using var import = await PostImportAsync(host, user);
        using var patch = await host.PatchAsync("ansible.builtin.copy", new { isEnabled = false }, user);

        await Problem.AssertAsync(import, 403, "forbidden");
        await Problem.AssertAsync(patch, 403, "forbidden");
        Assert.Equal(1, host.Tooling.Calls);
        Assert.Equal(21L, await host.CountAsync("SELECT count(*) FROM module_definitions WHERE is_enabled"));
    }

    // ---------------------------------------------------------------- list / detail / settings

    [Fact]
    public async Task List_is_sorted_by_fqcn_and_include_disabled_is_honoured_only_for_admin()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        Assert.Empty((await GetJsonAsync(host, "/api/v1/modules")).AsArray());
        await host.ImportAsync();
        using (var patch = await host.PatchAsync("ansible.builtin.git", new { isEnabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        }

        var author = (await GetJsonAsync(host, "/api/v1/modules?includeDisabled=true")).AsArray();
        var adminDefault = (await GetJsonAsync(host, "/api/v1/modules", "admin")).AsArray();
        var adminAll = (await GetJsonAsync(host, "/api/v1/modules?includeDisabled=true", "admin")).AsArray();

        Assert.Equal(20, author.Count);
        Assert.Equal(20, adminDefault.Count);
        Assert.Equal(21, adminAll.Count);
        var fqcns = adminAll.Select(m => m!["fqcn"]!.GetValue<string>()).ToList();
        Assert.Equal(fqcns.Order(StringComparer.Ordinal), fqcns);
        Assert.Equal(StubToolingHandler.FixtureModules.Order(StringComparer.Ordinal), fqcns);
        var git = Assert.Single(adminAll, m => m!["fqcn"]!.GetValue<string>() == "ansible.builtin.git")!;
        Assert.Equal(["fqcn", "shortDescription", "isEnabled"], git.AsObject().Select(p => p.Key));
        Assert.False(git["isEnabled"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("GET_URL", new[] { "ansible.builtin.get_url" })]
    [InlineData("apt-packages", new[] { "ansible.builtin.apt" })]
    [InlineData("%", new string[0])]
    [InlineData("t_u", new[] { "ansible.builtin.get_url" })]
    public async Task Search_is_a_case_insensitive_literal_substring_of_fqcn_or_description(string search, string[] expected)
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();

        var result = (await GetJsonAsync(host, "/api/v1/modules?search=" + Uri.EscapeDataString(search))).AsArray();

        Assert.Equal(expected, result.Select(m => m!["fqcn"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Search_longer_than_100_characters_is_400()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        using var client = host.As("author");

        using var response = await client.GetAsync("/api/v1/modules?search=" + new string('a', 101), TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal(["search"], errors.Keys);
    }

    [Fact]
    public async Task Get_returns_a_disabled_module_and_404_for_unknown_or_malformed_fqcns()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();
        using (var patch = await host.PatchAsync("ansible.builtin.shell", new { isEnabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        }

        var shell = await GetJsonAsync(host, "/api/v1/modules/ansible.builtin.shell", "reviewer");
        Assert.False(shell["isEnabled"]!.GetValue<bool>());

        using var client = host.As("author");
        foreach (var url in new[] { "/api/v1/modules/ansible.builtin.nope", "/api/v1/modules/Ansible.Builtin.Copy", "/api/v1/modules/copy", "/api/v1/modules/a.b.c.d" })
        {
            using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
            await Problem.AssertAsync(response, 404, "not_found");
        }
    }

    [Fact]
    public async Task Patch_toggles_with_one_event_per_change_and_none_for_the_current_value()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();

        using var disable = await host.PatchAsync("ansible.builtin.cron", new { isEnabled = false });
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        var body = await disable.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("ansible.builtin.cron", body.GetProperty("fqcn").GetString());
        Assert.False(body.GetProperty("isEnabled").GetBoolean());
        Assert.Equal(["fqcn", "shortDescription", "isEnabled"], body.EnumerateObject().Select(p => p.Name));

        using var same = await host.PatchAsync("ansible.builtin.cron", new { isEnabled = false });
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        using var enable = await host.PatchAsync("ansible.builtin.cron", new { isEnabled = true });
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        using var sameEnabled = await host.PatchAsync("ansible.builtin.cron", new { isEnabled = true });
        Assert.Equal(HttpStatusCode.OK, sameEnabled.StatusCode);

        Assert.Equal(1L, await host.CountAsync($"""
            SELECT count(*) FROM audit_events
            WHERE action = 'module.disabled' AND entity_type = 'module' AND entity_id = 'ansible.builtin.cron' AND actor_id = {AdminId}
              AND details = '{"{"}{"}"}'::jsonb
            """));
        Assert.Equal(1L, await host.CountAsync(
            $"SELECT count(*) FROM audit_events WHERE action = 'module.enabled' AND entity_id = 'ansible.builtin.cron' AND actor_id = {AdminId}"));
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM module_definitions WHERE fqcn = 'ansible.builtin.cron' AND is_enabled"));
    }

    [Theory]
    [InlineData("{}", "isEnabled")]
    [InlineData("""{"isEnabled": null}""", "isEnabled")]
    [InlineData("""{"isEnabled": "yes"}""", "isEnabled")]
    [InlineData("", "")]
    public async Task Patch_with_an_invalid_body_is_400(string body, string key)
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();
        using var client = host.As("admin");

        using var response = await client.PatchAsync(
            "/api/v1/modules/ansible.builtin.copy", new StringContent(body, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal([key], errors.Keys);
        Assert.Equal(0L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action LIKE 'module.%abled'"));
    }

    [Fact]
    public async Task Patch_of_an_unknown_or_malformed_fqcn_is_404_and_wrong_methods_are_405()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        using var admin = host.As("admin");

        using var unknown = await host.PatchAsync("ansible.builtin.copy", new { isEnabled = false });
        using var malformed = await host.PatchAsync("COPY", new { isEnabled = false });
        using var patchImport = await host.PatchAsync("import", new { isEnabled = false });
        using var getImport = await admin.GetAsync("/api/v1/modules/import", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(unknown, 404, "not_found");
        await Problem.AssertAsync(malformed, 404, "not_found");
        await Problem.AssertAsync(patchImport, 405, "method_not_allowed");
        await Problem.AssertAsync(getImport, 405, "method_not_allowed");
    }

    /// <summary>jsonb normalizes key order; compare with sorted keys.</summary>
    private static string Canonical(JsonNode node) => node switch
    {
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"\"{p.Key}\":{Canonical(p.Value!)}")) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(i => Canonical(i!))) + "]",
        _ => node.ToJsonString(),
    };
}
