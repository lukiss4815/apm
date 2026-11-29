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

    /// <summary>A short, safe reason when the settings are invalid; <c>null</c> when valid.</summary>
    public string? Validate()
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "Tooling:BaseUrl (Tooling__BaseUrl) must be an absolute http(s) URL.";
        }

        return TimeoutSeconds <= 0 ? "Tooling:TimeoutSeconds (Tooling__TimeoutSeconds) must be a positive number of seconds." : null;
    }
}
