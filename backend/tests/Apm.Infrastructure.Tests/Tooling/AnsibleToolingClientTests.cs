using System.Net;
using System.Text;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Infrastructure.Tooling;
using Microsoft.Extensions.Logging.Abstractions;

namespace Apm.Infrastructure.Tests.Tooling;

/// <summary>Error mapping of the tooling client (ansible-integration.md §7.1).</summary>
public sealed class AnsibleToolingClientTests
{
    private const string OkBody = """
        {"ansibleCore": "2.22.0", "docs": {"ansible.builtin.copy": {"short_description": "Copy", "options": {"dest": {"type": "path"}}}}, "missing": ["a.b.c"]}
        """;

    [Fact]
    public async Task Ok_maps_docs_and_missing_and_posts_the_fqcn_list()
    {
        var handler = StubHandler.Returning(() => Json(HttpStatusCode.OK, OkBody));

        var docs = await Client(handler).GetModuleDocsAsync(["ansible.builtin.copy", "a.b.c"], TestContext.Current.CancellationToken);

        Assert.Equal("2.22.0", docs.AnsibleCore);
        Assert.Equal(["a.b.c"], docs.Missing);
        Assert.Equal("path", docs.Docs["ansible.builtin.copy"]["options"]!["dest"]!["type"]!.GetValue<string>());
        Assert.Equal("http://tooling.test/v1/module-docs", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("""{"modules":["ansible.builtin.copy","a.b.c"]}""", handler.LastBody);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, ErrorCodes.AnsibleServiceUnavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, ErrorCodes.AnsibleServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound, ErrorCodes.AnsibleServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout, ErrorCodes.AnsibleServiceTimeout)]
    public async Task Tooling_errors_map_to_503_codes(HttpStatusCode status, string code)
    {
        var client = Client(StubHandler.Returning(() => Json(status, """{"title": "x"}""")));

        var ex = await Assert.ThrowsAsync<AppException>(() => client.GetModuleDocsAsync(["a.b.c"], TestContext.Current.CancellationToken));

        Assert.Equal(code, ex.Code);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"docs": {}, "missing": []}""")]
    [InlineData("""{"ansibleCore": "2.22.0", "docs": {"a.b.c": "text"}, "missing": []}""")]
    public async Task An_invalid_200_body_is_unavailable(string body)
    {
        var client = Client(StubHandler.Returning(() => Json(HttpStatusCode.OK, body)));

        var ex = await Assert.ThrowsAsync<AppException>(() => client.GetModuleDocsAsync(["a.b.c"], TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.AnsibleServiceUnavailable, ex.Code);
    }

    [Fact]
    public async Task A_connection_failure_is_unavailable()
    {
        var client = Client(StubHandler.Returning(() => throw new HttpRequestException("Connection refused")));

        var ex = await Assert.ThrowsAsync<AppException>(() => client.GetModuleDocsAsync(["a.b.c"], TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.AnsibleServiceUnavailable, ex.Code);
    }

    [Fact]
    public async Task The_client_timeout_is_ansible_service_timeout()
    {
        var handler = new StubHandler(async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Json(HttpStatusCode.OK, OkBody);
        });
        var client = Client(handler, TimeSpan.FromMilliseconds(200));

        var ex = await Assert.ThrowsAsync<AppException>(() => client.GetModuleDocsAsync(["a.b.c"], TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.AnsibleServiceTimeout, ex.Code);
    }

    [Fact]
    public async Task A_tooling_400_is_an_internal_error_not_a_client_error()
    {
        var client = Client(StubHandler.Returning(() => Json(HttpStatusCode.BadRequest, """{"title": "invalid"}""")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetModuleDocsAsync(["a.b.c"], TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(null, 75, false)]
    [InlineData("ansible-tooling:8080", 75, false)]
    [InlineData("ftp://x", 75, false)]
    [InlineData("http://ansible-tooling:8080", 0, false)]
    [InlineData("http://ansible-tooling:8080", 75, true)]
    public void Options_validation(string? baseUrl, int timeoutSeconds, bool valid)
        => Assert.Equal(valid, new ToolingOptions { BaseUrl = baseUrl, TimeoutSeconds = timeoutSeconds }.Validate().Count == 0);

    [Fact]
    public void Default_client_timeout_is_75_seconds()
        => Assert.Equal(75, new ToolingOptions().TimeoutSeconds);

    private static AnsibleToolingClient Client(HttpMessageHandler handler, TimeSpan? timeout = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://tooling.test/"), Timeout = timeout ?? TimeSpan.FromSeconds(75) },
            NullLogger<AnsibleToolingClient>.Instance);

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public static StubHandler Returning(Func<HttpResponseMessage> respond) => new(_ => Task.FromResult(respond()));

        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return await respond(cancellationToken);
        }
    }
}
