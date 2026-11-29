using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// Concurrent writes on the same host group or module are serialized by a row lock (SELECT … FOR UPDATE inside the
/// handler's transaction). Each race is ordered deterministically with <see cref="HeldLock"/>.
/// </summary>
public sealed class ConcurrencyTests(PostgresContainerFixture postgres)
{
    private const string LockGroup = "SELECT 1 FROM host_groups WHERE id = @id FOR UPDATE";

    private static async Task<Guid> CreateGroupAsync(ModuleHost host, string name)
    {
        using var admin = host.As("admin");
        using var response = await admin.PostAsJsonAsync("/api/v1/host-groups", new { name, description = "Old" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("id").GetGuid();
    }

    private static async Task<HttpResponseMessage> SendAsync(ModuleHost host, HttpMethod method, string url, object? body = null)
    {
        using var client = host.As("admin");
        using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Update_waiting_behind_an_archive_gets_409_and_writes_no_update_event()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        var id = await CreateGroupAsync(host, "web");
        var url = $"/api/v1/host-groups/{id}";

        await using var held = await HeldLock.AcquireAsync(host.ConnectionString, LockGroup, ("id", id));
        var archive = SendAsync(host, HttpMethod.Delete, url);
        await held.WaitForWaitersAsync(1);
        var update = SendAsync(host, HttpMethod.Put, url, new { description = "New" });
        await held.WaitForWaitersAsync(2);
        await held.ReleaseAsync();

        using var archived = await archive;
        using var updated = await update;
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        await Problem.AssertAsync(updated, 409, "host_group_archived");
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM host_groups WHERE id = @id AND is_archived AND description = 'Old'", ("id", id)));
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'host_group.archived' AND entity_id = @id", ("id", id.ToString())));
        Assert.Equal(0L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'host_group.updated' AND entity_id = @id", ("id", id.ToString())));
    }

    [Fact]
    public async Task Two_concurrent_archives_give_one_204_one_409_and_one_event()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        var id = await CreateGroupAsync(host, "database");
        var url = $"/api/v1/host-groups/{id}";

        await using var held = await HeldLock.AcquireAsync(host.ConnectionString, LockGroup, ("id", id));
        var first = SendAsync(host, HttpMethod.Delete, url);
        await held.WaitForWaitersAsync(1);
        var second = SendAsync(host, HttpMethod.Delete, url);
        await held.WaitForWaitersAsync(2);
        await held.ReleaseAsync();

        using var firstResponse = await first;
        using var secondResponse = await second;
        Assert.Equal(HttpStatusCode.NoContent, firstResponse.StatusCode);
        await Problem.AssertAsync(secondResponse, 409, "host_group_archived");
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'host_group.archived' AND entity_id = @id", ("id", id.ToString())));
    }

    [Fact]
    public async Task Two_concurrent_identical_patches_write_one_event()
    {
        await using var host = await ModuleHost.StartAsync(postgres);
        await host.ImportAsync();
        const string Url = "/api/v1/modules/ansible.builtin.shell";

        await using var held = await HeldLock.AcquireAsync(
            host.ConnectionString, "SELECT 1 FROM module_definitions WHERE fqcn = 'ansible.builtin.shell' FOR UPDATE");
        var first = SendAsync(host, HttpMethod.Patch, Url, new { isEnabled = false });
        await held.WaitForWaitersAsync(1);
        var second = SendAsync(host, HttpMethod.Patch, Url, new { isEnabled = false });
        await held.WaitForWaitersAsync(2);
        await held.ReleaseAsync();

        using var firstResponse = await first;
        using var secondResponse = await second;
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.False((await secondResponse.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("isEnabled").GetBoolean());
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'module.disabled' AND entity_id = 'ansible.builtin.shell'"));
        Assert.Equal(0L, await host.CountAsync("SELECT count(*) FROM module_definitions WHERE fqcn = 'ansible.builtin.shell' AND is_enabled"));
    }
}
