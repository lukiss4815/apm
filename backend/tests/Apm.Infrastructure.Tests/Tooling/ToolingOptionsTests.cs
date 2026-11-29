using Apm.Infrastructure.Tooling;

namespace Apm.Infrastructure.Tests.Tooling;

/// <summary>Validation messages of the Tooling section never show credentials or a query of the configured URL.</summary>
public sealed class ToolingOptionsTests
{
    [Theory]
    [InlineData("http://ansible-tooling:8080", "http://ansible-tooling:8080")]
    [InlineData("ftp://svc:s3cr3t@tooling", "ftp://***@tooling")]
    [InlineData("ftp://svc:s3cr3t@tooling:8080/path", "ftp://***@tooling:8080/path")]
    [InlineData("ftp://tooling/x?token=abc", "ftp://tooling/x?***")]
    [InlineData("ftp://u:p@tooling?token=abc#frag", "ftp://***@tooling?***")]
    [InlineData("svc:s3cr3t@tooling:8080", "***@tooling:8080")]
    [InlineData("ftp://a@b@tooling/x", "ftp://***@tooling/x")]
    [InlineData("ftp://tooling/user@path", "ftp://tooling/user@path")]
    [InlineData("not a url", "not a url")]
    public void Redact_hides_user_info_and_query(string value, string expected)
        => Assert.Equal(expected, ToolingOptions.Redact(value));

    [Theory]
    [InlineData(1, true)]
    [InlineData(600, true)]
    [InlineData(0, false)]
    [InlineData(601, false)]
    [InlineData(int.MaxValue, false)]
    public void Timeout_must_be_from_1_to_600_seconds(int seconds, bool valid)
        => Assert.Equal(valid, new ToolingOptions { BaseUrl = "http://ansible-tooling:8080", TimeoutSeconds = seconds }.Validate().Count == 0);

    [Fact]
    public void An_invalid_url_with_credentials_is_reported_redacted()
    {
        var message = Assert.Single(new ToolingOptions { BaseUrl = "ftp://svc:s3cr3t@tooling/?token=abc" }.Validate());

        Assert.Equal("Tooling:BaseUrl 'ftp://***@tooling/?***' is not an absolute http(s) URL (env Tooling__BaseUrl).", message);
    }
}
