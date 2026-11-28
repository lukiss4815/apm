using Microsoft.Extensions.Options;

namespace Apm.Api.Auth;

/// <summary>
/// Validates the <c>Auth</c> section when the host starts (<c>ValidateOnStart</c>), so a wrong configuration stops the
/// application with a clear message instead of turning every authenticated request into a 500.
/// <list type="bullet">
/// <item>Issuer, Audience and MetadataAddress are required in every environment; Issuer and MetadataAddress must be absolute http(s) URLs.</item>
/// <item>Outside Development, <c>RequireHttpsMetadata=false</c> is rejected ("false only in Development", authentication.md §3).</item>
/// <item>In every environment, <c>RequireHttpsMetadata=true</c> together with an <c>http://</c> MetadataAddress is rejected
/// (JwtBearer would refuse it on the first request). Development sets <c>RequireHttpsMetadata=false</c> in
/// appsettings.Development.json.</item>
/// </list>
/// </summary>
public sealed class AuthOptionsValidator(IHostEnvironment environment) : IValidateOptions<AuthOptions>
{
    public ValidateOptionsResult Validate(string? name, AuthOptions options)
    {
        var failures = new List<string>();

        RequireUrl(failures, nameof(AuthOptions.Issuer), options.Issuer);
        RequireUrl(failures, nameof(AuthOptions.MetadataAddress), options.MetadataAddress);
        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add($"{AuthOptions.SectionName}:{nameof(AuthOptions.Audience)} is required (env {AuthOptions.SectionName}__{nameof(AuthOptions.Audience)}).");
        }

        if (!environment.IsDevelopment() && !options.RequireHttpsMetadata)
        {
            failures.Add(
                $"{AuthOptions.SectionName}:{nameof(AuthOptions.RequireHttpsMetadata)}=false is allowed only in Development "
                + $"(environment is '{environment.EnvironmentName}', authentication.md §3). Use an https:// metadata URL.");
        }

        // JwtBearer refuses this combination in every environment (on the first authenticated request), so it is a
        // startup error everywhere.
        if (options.RequireHttpsMetadata
            && Uri.TryCreate(options.MetadataAddress, UriKind.Absolute, out var metadata)
            && metadata.Scheme == Uri.UriSchemeHttp)
        {
            var remedy = environment.IsDevelopment()
                ? "Use an https:// metadata URL, or set Auth:RequireHttpsMetadata=false (allowed in Development only; appsettings.Development.json does this)."
                : "Use an https:// metadata URL outside Development (RequireHttpsMetadata=false is meant for Development only).";
            failures.Add(
                $"{AuthOptions.SectionName}:{nameof(AuthOptions.MetadataAddress)} '{options.MetadataAddress}' uses http:// but "
                + $"{AuthOptions.SectionName}:{nameof(AuthOptions.RequireHttpsMetadata)} is true in environment '{environment.EnvironmentName}'. "
                + remedy);
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void RequireUrl(List<string> failures, string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            failures.Add($"{AuthOptions.SectionName}:{key} is required (env {AuthOptions.SectionName}__{key}).");
        }
        else if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            failures.Add($"{AuthOptions.SectionName}:{key} '{value}' is not an absolute http(s) URL.");
        }
    }
}
