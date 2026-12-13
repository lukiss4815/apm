using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Replaces the tooling service behind the real <c>AnsibleToolingClient</c> (B2 verification approach). Serves
/// <c>POST /v1/module-docs</c> from the recorded ansible-doc 2.22.0 fixture: requested FQCNs that are not in the fixture are
/// reported in <c>missing</c>. Can simulate another <c>ansibleCore</c>, an error status (400/500/503/504), an unreachable
/// service and a number of failures before success. Thread-safe; counts calls.
/// <para>
/// <c>POST /v1/validate</c> (B4) answers <see cref="ValidateResponder"/> (default: both tools pass without issues), or
/// <see cref="ValidateFailWith"/>; it records every request (<see cref="ValidateRequests"/>), can wait
/// (<see cref="ValidateDelay"/>) and runs <see cref="OnValidate"/> before answering (races during the tooling call).
/// </para>
/// </summary>
public sealed class StubToolingHandler : HttpMessageHandler
{
    public static readonly string FixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ansible-doc-2.22.0.docs.json");

    private static readonly Lazy<JsonObject> Fixture = new(() => JsonNode.Parse(File.ReadAllText(FixturePath))!.AsObject());

    private int _calls;

    /// <summary>Version reported in successful responses.</summary>
    public string AnsibleCore { get; set; } = "2.22.0";

    /// <summary>When set, every call fails with this status (a ProblemDetails body) – unless <see cref="FailuresBeforeSuccess"/> is used.</summary>
    public HttpStatusCode? FailWith { get; set; }

    /// <summary>When set, every call fails with a connection error (service down / unreachable).</summary>
    public bool Unreachable { get; set; }

    /// <summary>The first N calls fail (with <see cref="FailWith"/>, default 503), later calls succeed.</summary>
    public int FailuresBeforeSuccess { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>Body of a successful <c>/v1/validate</c> for the posted YAML; default <see cref="Passing"/>.</summary>
    public Func<string, JsonObject> ValidateResponder { get; set; } = _ => Passing();

    /// <summary>When set, <c>/v1/validate</c> fails with this status (a ProblemDetails body).</summary>
    public HttpStatusCode? ValidateFailWith { get; set; }

    /// <summary>Waits before answering <c>/v1/validate</c> (honours cancellation, e.g. the client timeout).</summary>
    public TimeSpan ValidateDelay { get; set; }

    /// <summary>Runs before <c>/v1/validate</c> answers: a concurrent change while the tools run.</summary>
    public Func<Task>? OnValidate { get; set; }

    /// <summary>Every <c>/v1/validate</c> request: the YAML and the groups.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<(string Yaml, string[] Groups)> ValidateRequests { get; } = new();

    /// <summary>The last validated YAML.</summary>
    public string? LastValidatedYaml => ValidateRequests.LastOrDefault().Yaml;

    /// <summary>Back to the default <c>/v1/validate</c> behaviour.</summary>
    public void ResetValidate()
    {
        ValidateResponder = _ => Passing();
        ValidateFailWith = null;
        ValidateDelay = TimeSpan.Zero;
        OnValidate = null;
        Unreachable = false;
    }

    public static JsonObject Run(bool success, int exitCode, params JsonObject[] issues) => new()
    {
        ["success"] = success,
        ["exitCode"] = exitCode,
        ["timedOut"] = false,
        ["durationMs"] = 123,
        ["output"] = success ? "playbook: playbook.yml" : "[ERROR]: see issues",
        ["issues"] = new JsonArray(issues.Select(i => (JsonNode)i).ToArray()),
    };

    public static JsonObject Issue(int? line, string rule, string message, string level = "error") => new()
    {
        ["line"] = line,
        ["column"] = line is null ? null : 7,
        ["rule"] = rule,
        ["message"] = message,
        ["level"] = level,
    };

    public static JsonObject Result(JsonObject syntaxCheck, JsonObject? lint) => new()
    {
        ["ansibleCore"] = "2.22.0",
        ["ansibleLint"] = "26.11.0",
        ["syntaxCheck"] = syntaxCheck,
        ["lint"] = lint,
    };

    /// <summary>syntax-check exit 0, ansible-lint exit 0, no issues.</summary>
    public static JsonObject Passing() => Result(Run(true, 0), Run(true, 0));

    /// <summary>syntax-check exit 0, ansible-lint exit 2 with <paramref name="issues"/>.</summary>
    public static JsonObject LintFailing(params JsonObject[] issues) => Result(Run(true, 0), Run(false, 2, issues));

    /// <summary>syntax-check exit 4 with <paramref name="issues"/>; lint not run.</summary>
    public static JsonObject SyntaxFailing(params JsonObject[] issues) => Result(Run(false, 4, issues), null);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        if (request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/v1/validate")
        {
            return await ValidateAsync(request, cancellationToken);
        }

        if (request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath != "/v1/module-docs")
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (Unreachable)
        {
            throw new HttpRequestException("Connection refused (stub)");
        }

        if (FailuresBeforeSuccess > 0 ? call <= FailuresBeforeSuccess : FailWith is not null)
        {
            var status = FailWith ?? HttpStatusCode.ServiceUnavailable;
            return new HttpResponseMessage(status)
            {
                Content = new StringContent($$"""{"title": "stub failure", "status": {{(int)status}}}""", Encoding.UTF8, "application/problem+json"),
            };
        }

        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
        var docs = new JsonObject();
        var missing = new JsonArray();
        foreach (var fqcn in body["modules"]!.AsArray().Select(m => m!.GetValue<string>()))
        {
            if (Fixture.Value.TryGetPropertyValue(fqcn, out var doc))
            {
                docs[fqcn] = doc!.DeepClone();
            }
            else
            {
                missing.Add(fqcn);
            }
        }

        var response = new JsonObject { ["ansibleCore"] = AnsibleCore, ["docs"] = docs, ["missing"] = missing };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(response.ToJsonString(), Encoding.UTF8, "application/json"),
        };
    }

    private async Task<HttpResponseMessage> ValidateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Unreachable)
        {
            throw new HttpRequestException("Connection refused (stub)");
        }

        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
        var yaml = body["yaml"]!.GetValue<string>();
        ValidateRequests.Enqueue((yaml, body["groups"]!.AsArray().Select(g => g!.GetValue<string>()).ToArray()));

        if (ValidateDelay > TimeSpan.Zero)
        {
            await Task.Delay(ValidateDelay, cancellationToken);
        }

        if (OnValidate is { } hook)
        {
            await hook();
        }

        if (ValidateFailWith is { } status)
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent($$"""{"title": "stub failure", "status": {{(int)status}}}""", Encoding.UTF8, "application/problem+json"),
            };
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(ValidateResponder(yaml).ToJsonString(), Encoding.UTF8, "application/json"),
        };
    }

    /// <summary>The FQCNs of the fixture, in order.</summary>
    public static IReadOnlyList<string> FixtureModules => Fixture.Value.Select(p => p.Key).ToList();

    internal static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);
}
