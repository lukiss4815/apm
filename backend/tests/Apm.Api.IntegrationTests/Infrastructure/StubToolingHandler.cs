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

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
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

    /// <summary>The FQCNs of the fixture, in order.</summary>
    public static IReadOnlyList<string> FixtureModules => Fixture.Value.Select(p => p.Key).ToList();

    internal static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);
}
