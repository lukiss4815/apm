using System.Net;
using System.Text;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Interfaces;
using Apm.Infrastructure.Tooling;
using Microsoft.Extensions.Logging;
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

    [Fact]
    public async Task A_tooling_413_is_an_internal_error_like_a_400_and_is_logged_as_an_error()
    {
        var logger = new ListLogger();
        var client = Client(StubHandler.Returning(() => Json(HttpStatusCode.RequestEntityTooLarge, """{"title": "too large"}""")), logger: logger);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetModuleDocsAsync(["a.b.c"], TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ValidateAsync("---\n", ["web"], TestContext.Current.CancellationToken));
        Assert.Equal(2, logger.Entries.Count(e => e.Level == LogLevel.Error && e.Message.Contains("(413)", StringComparison.Ordinal)));
    }

    // ---- POST /v1/validate (B4) ------------------------------------------------------------------------------------

    private const string Passed = """{"success": true, "exitCode": 0, "timedOut": false, "durationMs": 512, "output": "playbook: playbook.yml", "issues": []}""";

    private const string LintFailed = """
        {"success": false, "exitCode": 2, "timedOut": false, "durationMs": 2210, "output": "{}",
         "issues": [{"line": 12, "column": 7, "rule": "no-changed-when", "message": "Commands should not change things", "level": "error"},
                    {"line": null, "column": null, "rule": "name[casing]", "message": "All names should start with an uppercase letter.", "level": "warning"}]}
        """;

    private static string ValidateBody(string syntaxCheck, string? lint) =>
        $$"""{"ansibleCore": "2.22.0", "ansibleLint": "26.11.0", "syntaxCheck": {{syntaxCheck}}, "lint": {{lint ?? "null"}}}""";

    [Fact]
    public async Task Validate_posts_yaml_and_groups_and_maps_both_runs()
    {
        var handler = StubHandler.Returning(() => Json(HttpStatusCode.OK, ValidateBody(Passed, LintFailed)));

        var result = await Client(handler).ValidateAsync("---\n- name: x\n", ["web", "database"], TestContext.Current.CancellationToken);

        Assert.Equal("http://tooling.test/v1/validate", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("""{"yaml":"---\n- name: x\n","groups":["web","database"]}""", handler.LastBody);
        Assert.Equal(("2.22.0", "26.11.0"), (result.AnsibleCore, result.AnsibleLint));
        Assert.Equal(new ToolRunResult(true, 512, "playbook: playbook.yml", []), result.SyntaxCheck with { Issues = [] });
        Assert.NotNull(result.Lint);
        Assert.False(result.Lint.Success);
        Assert.Equal(2210, result.Lint.DurationMs);
        Assert.Equal(
            [new ToolFinding(12, 7, "no-changed-when", "Commands should not change things", "error"),
             new ToolFinding(null, null, "name[casing]", "All names should start with an uppercase letter.", "warning")],
            result.Lint.Issues);
    }

    /// <summary>
    /// B4b review finding 1: YAML of the level-1 limit (1 048 576 UTF-8 bytes) must fit the tooling's 4 MiB body limit
    /// (ansible-integration.md §7.1) whatever it contains. The default encoder escapes HTML-sensitive ASCII as 6-byte
    /// <c>\u00XX</c> (6×); the request must stay below 4×. Characters outside the BMP (4 UTF-8 bytes → 12-byte escaped
    /// pair, 3×) are the worst case that remains.
    /// </summary>
    [Theory]
    [InlineData("<")]
    [InlineData("&'+`>")]
    [InlineData("\U0001F600")]
    [InlineData("<\"\\é中\U0001F600\n\t")]
    public async Task Validate_request_for_yaml_of_the_level_1_limit_fits_the_tooling_body_limit(string filler)
    {
        const int maxYamlBytes = 1024 * 1024;
        const int toolingBodyLimit = 4 * 1024 * 1024;
        var utf8 = new UTF8Encoding(false);
        var fillerBytes = utf8.GetByteCount(filler);
        var yaml = new StringBuilder().Insert(0, filler, maxYamlBytes / fillerBytes);
        yaml.Append('x', maxYamlBytes - (maxYamlBytes / fillerBytes * fillerBytes));

        var text = yaml.ToString();
        Assert.Equal(maxYamlBytes, utf8.GetByteCount(text));
        var handler = StubHandler.Returning(() => Json(HttpStatusCode.OK, ValidateBody(Passed, Passed)));

        await Client(handler).ValidateAsync(text, ["web"], TestContext.Current.CancellationToken);

        var bodyBytes = utf8.GetByteCount(handler.LastBody!);
        Assert.True(bodyBytes < toolingBodyLimit, $"request body {bodyBytes} bytes ≥ {toolingBodyLimit}");
        Assert.Equal(text, System.Text.Json.JsonDocument.Parse(handler.LastBody!).RootElement.GetProperty("yaml").GetString());
    }

    [Fact]
    public async Task Validate_with_failed_syntax_check_has_no_lint_run()
    {
        const string failed = """{"success": false, "exitCode": 4, "timedOut": false, "durationMs": 300, "output": "[ERROR]: x", "issues": [{"line": 3, "column": 1, "rule": "syntax-check", "message": "x", "level": "error"}]}""";
        var client = Client(StubHandler.Returning(() => Json(HttpStatusCode.OK, ValidateBody(failed, null))));

        var result = await client.ValidateAsync("---\n", ["web"], TestContext.Current.CancellationToken);

        Assert.False(result.SyntaxCheck.Success);
        Assert.Null(result.Lint);
        Assert.Single(result.SyntaxCheck.Issues);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, ErrorCodes.AnsibleServiceUnavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, ErrorCodes.AnsibleServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout, ErrorCodes.AnsibleServiceTimeout)]
    public async Task Validate_tooling_errors_map_to_503_codes(HttpStatusCode status, string code)
    {
        var client = Client(StubHandler.Returning(() => Json(status, """{"title": "x", "timedOut": true}""")));

        var ex = await Assert.ThrowsAsync<AppException>(() => client.ValidateAsync("---\n", ["web"], TestContext.Current.CancellationToken));

        Assert.Equal(code, ex.Code);
    }

    [Fact]
    public async Task Validate_connection_failure_is_unavailable_and_client_timeout_is_timeout()
    {
        var down = Client(StubHandler.Returning(() => throw new HttpRequestException("Connection refused")));
        var slow = Client(
            new StubHandler(async ct =>
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                return Json(HttpStatusCode.OK, ValidateBody(Passed, Passed));
            }),
            TimeSpan.FromMilliseconds(200));

        var unavailable = await Assert.ThrowsAsync<AppException>(() => down.ValidateAsync("---\n", ["web"], TestContext.Current.CancellationToken));
        var timeout = await Assert.ThrowsAsync<AppException>(() => slow.ValidateAsync("---\n", ["web"], TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.AnsibleServiceUnavailable, unavailable.Code);
        Assert.Equal(ErrorCodes.AnsibleServiceTimeout, timeout.Code);
    }

    [Fact]
    public async Task Validate_400_is_an_internal_error()
    {
        var client = Client(StubHandler.Returning(() => Json(HttpStatusCode.BadRequest, """{"title": "invalid"}""")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ValidateAsync("---\n", ["web"], TestContext.Current.CancellationToken));
    }

    public static TheoryData<string> InconsistentValidateBodies => new()
    {
        "not json",
        "null",
        """{"ansibleLint": "26.11.0", "syntaxCheck": {}, "lint": null}""",                         // no ansibleCore
        ValidateBody(Passed, null),                                                                   // syntax-check passed, lint missing
        ValidateBody(Passed.Replace("true, \"exitCode\": 0", "false, \"exitCode\": 4", StringComparison.Ordinal), Passed), // lint after a failed syntax-check
        ValidateBody(Passed.Replace("\"timedOut\": false", "\"timedOut\": true", StringComparison.Ordinal), Passed),        // timed out in a 200
        ValidateBody(Passed.Replace("512", "-1", StringComparison.Ordinal), Passed),                                         // negative duration
        ValidateBody(Passed.Replace("512", "3000000000", StringComparison.Ordinal), Passed),                                 // duration over int
        ValidateBody(Passed.Replace("\"playbook: playbook.yml\"", "\"" + new string('x', 262_145) + "\"", StringComparison.Ordinal), Passed), // output over the stored limit
        ValidateBody(Passed, LintFailed.Replace("\"rule\": \"no-changed-when\", ", "", StringComparison.Ordinal)),            // issue without rule
        ValidateBody(Passed, LintFailed.Replace("\"level\": \"error\"", "\"level\": \"\"", StringComparison.Ordinal)),        // issue without level
        ValidateBody(Passed.Replace(", \"issues\": []", "", StringComparison.Ordinal), Passed),                              // no issues array
    };

    [Theory]
    [MemberData(nameof(InconsistentValidateBodies))]
    public async Task Validate_inconsistent_200_body_is_unavailable_and_logged_as_an_error(string body)
    {
        var logger = new ListLogger();
        var client = Client(StubHandler.Returning(() => Json(HttpStatusCode.OK, body)), logger: logger);

        var ex = await Assert.ThrowsAsync<AppException>(() => client.ValidateAsync("---\n", ["web"], TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.AnsibleServiceUnavailable, ex.Code);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Validate_output_of_exactly_the_stored_limit_is_accepted_and_nul_is_replaced()
    {
        var output = new string('x', AnsibleToolingClient.MaxOutputLength - 2) + "\\u0000y";
        var body = ValidateBody(Passed.Replace("\"playbook: playbook.yml\"", "\"" + output + "\"", StringComparison.Ordinal), Passed);
        var client = Client(StubHandler.Returning(() => Json(HttpStatusCode.OK, body)));

        var result = await client.ValidateAsync("---\n", ["web"], TestContext.Current.CancellationToken);

        Assert.Equal(AnsibleToolingClient.MaxOutputLength, result.SyntaxCheck.Output.Length);
        Assert.EndsWith("�y", result.SyntaxCheck.Output, StringComparison.Ordinal);
        Assert.DoesNotContain('\0', result.SyntaxCheck.Output);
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

    private static AnsibleToolingClient Client(HttpMessageHandler handler, TimeSpan? timeout = null, ILogger<AnsibleToolingClient>? logger = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://tooling.test/"), Timeout = timeout ?? TimeSpan.FromSeconds(75) },
            logger ?? NullLogger<AnsibleToolingClient>.Instance);

    private sealed class ListLogger : ILogger<AnsibleToolingClient>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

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
