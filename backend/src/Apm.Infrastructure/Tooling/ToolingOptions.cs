using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Apm.Infrastructure.Tooling;

/// <summary>Settings of the API → tooling HTTP client (section <c>Tooling</c>).</summary>
public sealed class ToolingOptions
{
    public const string SectionName = "Tooling";

    /// <summary>
    /// 75 s (api.md §9). Must stay above the tooling's per-process timeout (<c>Tooling__ProcessTimeoutSeconds</c> = 30 s,
    /// ansible-integration.md §7.2): a slow process is then killed by the tooling and reported as 504 →
    /// <c>ansible_service_timeout</c>; this client timeout is only the fallback for a hung service.
    /// </summary>
    public const int DefaultTimeoutSeconds = 75;

    /// <summary>Base URL of the tooling service, e.g. <c>http://ansible-tooling:8080</c>.</summary>
    public string? BaseUrl { get; set; }

    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    /// <summary>
    /// Upper limit of <see cref="TimeoutSeconds"/>: far above any useful value, and far below what <c>HttpClient.Timeout</c>
    /// accepts (≈ 24.8 days), so a typo fails at startup instead of on the first tooling call.
    /// </summary>
    public const int MaxTimeoutSeconds = 600;

    /// <summary>
    /// Every problem of the settings as a clear sentence (empty when valid), like the Auth options (authentication.md §3).
    /// <paramref name="timeoutText"/> is the raw configured value, so an unparsable value is shown as written. A shown
    /// URL never contains credentials or a query (<see cref="Redact"/>), because the message is logged at Critical.
    /// </summary>
    public IReadOnlyList<string> Validate(string? timeoutText = null)
    {
        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            failures.Add($"{SectionName}:BaseUrl is required (env {SectionName}__BaseUrl).");
        }
        else if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            failures.Add($"{SectionName}:BaseUrl '{Redact(BaseUrl)}' is not an absolute http(s) URL (env {SectionName}__BaseUrl).");
        }

        if (TimeoutSeconds is <= 0 or > MaxTimeoutSeconds)
        {
            var shown = timeoutText ?? TimeoutSeconds.ToString(CultureInfo.InvariantCulture);
            failures.Add(
                $"{SectionName}:TimeoutSeconds must be a whole number of seconds from 1 to {MaxTimeoutSeconds} (env {SectionName}__TimeoutSeconds), but is '{shown}'.");
        }

        return failures;
    }

    /// <summary>
    /// The value with a possible user-info part (<c>user:password@</c>) and query/fragment replaced by <c>***</c>, also when
    /// the value is not a valid URL – a misconfigured URL may still carry a secret.
    /// </summary>
    internal static string Redact(string value)
    {
        var authorityStart = value.IndexOf("://", StringComparison.Ordinal);
        authorityStart = authorityStart < 0 ? 0 : authorityStart + 3;

        var queryStart = value.IndexOfAny(['?', '#'], authorityStart);
        var withoutQuery = queryStart < 0 ? value : value[..queryStart] + value[queryStart] + "***";

        var authorityEnd = withoutQuery.IndexOfAny(['/', '?', '#'], authorityStart);
        var authority = authorityEnd < 0 ? withoutQuery[authorityStart..] : withoutQuery[authorityStart..authorityEnd];
        var at = authority.LastIndexOf('@');
        return at < 0 ? withoutQuery : withoutQuery[..authorityStart] + "***@" + withoutQuery[(authorityStart + at + 1)..];
    }
}

/// <summary>
/// Validates the <c>Tooling</c> section at startup (<c>ValidateOnStart</c>; Program.cs runs it before the migrations), so
/// a wrong tooling configuration stops the API with a clear message instead of failing on the first import.
/// </summary>
internal sealed class ToolingOptionsValidator(IConfiguration configuration) : IValidateOptions<ToolingOptions>
{
    public ValidateOptionsResult Validate(string? name, ToolingOptions options)
    {
        var failures = options.Validate(configuration[$"{ToolingOptions.SectionName}:TimeoutSeconds"]);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
