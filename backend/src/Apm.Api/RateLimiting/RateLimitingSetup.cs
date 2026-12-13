using System.Globalization;
using System.Threading.RateLimiting;
using Apm.Api.Auth;
using Apm.Api.Errors;
using Apm.Application.Common.Errors;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Apm.Api.RateLimiting;

/// <summary>
/// Settings of the two rate limits of api.md §9 (section <c>RateLimiting</c>, env <c>RateLimiting__…</c>). The defaults
/// are the contract values; they are configurable (backend-architecture.md §18.2) and validated on start.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary><c>validateVersion</c>: fixed window, 10 requests per 60 s per user.</summary>
    public WindowLimitOptions Validation { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    /// <summary><c>previewVersionYaml</c>: sliding window, 120 requests per 60 s per user, in 6 segments of 10 s.</summary>
    public WindowLimitOptions Preview { get; set; } = new() { PermitLimit = 120, WindowSeconds = 60, SegmentsPerWindow = 6 };
}

/// <summary>One limit: permits per window; <see cref="SegmentsPerWindow"/> is used by the sliding window only.</summary>
public sealed class WindowLimitOptions
{
    public const int MaxPermitLimit = 100_000;
    public const int MaxWindowSeconds = 3600;

    public int PermitLimit { get; set; }

    public int WindowSeconds { get; set; }

    public int SegmentsPerWindow { get; set; } = 1;
}

/// <summary>
/// Validates the <c>RateLimiting</c> section at startup (<c>ValidateOnStart</c>; Program.cs runs it before the migrations),
/// one clear sentence per problem with the value as configured (also an unparsable one), like the Tooling options.
/// </summary>
public sealed class RateLimitingOptionsValidator(IConfiguration configuration) : IValidateOptions<RateLimitingOptions>
{
    public ValidateOptionsResult Validate(string? name, RateLimitingOptions options)
    {
        var failures = new List<string>();
        Check(failures, nameof(RateLimitingOptions.Validation), options.Validation, sliding: false);
        Check(failures, nameof(RateLimitingOptions.Preview), options.Preview, sliding: true);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private void Check(List<string> failures, string limit, WindowLimitOptions options, bool sliding)
    {
        if (options.PermitLimit is < 1 or > WindowLimitOptions.MaxPermitLimit)
        {
            failures.Add(Message(limit, nameof(WindowLimitOptions.PermitLimit), $"from 1 to {WindowLimitOptions.MaxPermitLimit}", options.PermitLimit));
        }

        if (options.WindowSeconds is < 1 or > WindowLimitOptions.MaxWindowSeconds)
        {
            failures.Add(Message(limit, nameof(WindowLimitOptions.WindowSeconds), $"from 1 to {WindowLimitOptions.MaxWindowSeconds}", options.WindowSeconds));
        }

        if (sliding && (options.SegmentsPerWindow < 1 || options.SegmentsPerWindow > Math.Max(1, options.WindowSeconds)))
        {
            failures.Add(Message(limit, nameof(WindowLimitOptions.SegmentsPerWindow), "from 1 to WindowSeconds", options.SegmentsPerWindow));
        }
    }

    private string Message(string limit, string key, string range, int value)
    {
        var path = $"{RateLimitingOptions.SectionName}:{limit}:{key}";
        var shown = configuration[path] ?? value.ToString(CultureInfo.InvariantCulture);
        return $"{path} must be a whole number {range} (env {path.Replace(":", "__", StringComparison.Ordinal)}), but is '{shown}'.";
    }

    /// <summary>
    /// Reads the section over the defaults. A value that is not a whole number becomes 0, which the validator reports
    /// with the configured text (no binder exception without the key).
    /// </summary>
    internal static void Bind(IConfiguration configuration, RateLimitingOptions options)
    {
        Read(configuration, nameof(RateLimitingOptions.Validation), options.Validation);
        Read(configuration, nameof(RateLimitingOptions.Preview), options.Preview);
    }

    private static void Read(IConfiguration configuration, string limit, WindowLimitOptions options)
    {
        var section = configuration.GetSection($"{RateLimitingOptions.SectionName}:{limit}");
        options.PermitLimit = Parse(section[nameof(WindowLimitOptions.PermitLimit)], options.PermitLimit);
        options.WindowSeconds = Parse(section[nameof(WindowLimitOptions.WindowSeconds)], options.WindowSeconds);
        options.SegmentsPerWindow = Parse(section[nameof(WindowLimitOptions.SegmentsPerWindow)], options.SegmentsPerWindow);
    }

    private static int Parse(string? text, int current) =>
        text is null ? current : int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : 0;
}

/// <summary>
/// The rate limits of api.md §9, partitioned by the token's <c>sub</c>. The middleware runs after authorization and before
/// model binding (api.md §3 step 1c): every request that reaches it counts; a rejected one gets 429 <c>rate_limited</c>
/// ProblemDetails with <c>Retry-After</c>.
/// </summary>
public static class RateLimitingSetup
{
    public const string ValidationPolicy = "validation";
    public const string PreviewPolicy = "preview";

    /// <summary>Partition of a request without <c>sub</c> (not expected after authentication): one shared bucket, fail closed.</summary>
    internal const string NoSubjectPartition = "\u0000no-sub";

    public static IServiceCollection AddApmRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<RateLimitingOptions>()
            .Configure<IConfiguration>((options, config) => RateLimitingOptionsValidator.Bind(config, options))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RateLimitingOptions>, RateLimitingOptionsValidator>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy(ValidationPolicy, context =>
            {
                var limit = Settings(context).Validation;
                return RateLimitPartition.GetFixedWindowLimiter(PartitionKey(context), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit.PermitLimit,
                    Window = TimeSpan.FromSeconds(limit.WindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });

            options.AddPolicy(PreviewPolicy, context =>
            {
                var limit = Settings(context).Preview;
                return RateLimitPartition.GetSlidingWindowLimiter(PartitionKey(context), _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = limit.PermitLimit,
                    Window = TimeSpan.FromSeconds(limit.WindowSeconds),
                    SegmentsPerWindow = limit.SegmentsPerWindow,
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });

            options.OnRejected = async (context, _) =>
            {
                var http = context.HttpContext;
                // The limiter's own estimate when it gives one (the fixed window reports a whole window, an upper bound),
                // otherwise the window of the endpoint's policy – a permit is free again after at most one window.
                var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? (int)Math.Ceiling(retryAfter.TotalSeconds)
                    : WindowOf(http);
                http.Response.Headers.RetryAfter = Math.Max(1, seconds).ToString(CultureInfo.InvariantCulture);
                await http.RequestServices.GetRequiredService<ProblemWriter>()
                    .WriteAsync(http, StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited, "Too many requests. Try again later.");
            };
        });

        return services;
    }

    private static RateLimitingOptions Settings(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;

    private static int WindowOf(HttpContext context)
    {
        var settings = Settings(context);
        return context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == PreviewPolicy
            ? settings.Preview.WindowSeconds
            : settings.Validation.WindowSeconds;
    }

    private static string PartitionKey(HttpContext context) =>
        context.User.FindFirst(ApmClaimTypes.Subject)?.Value is { Length: > 0 } subject ? subject : NoSubjectPartition;
}
