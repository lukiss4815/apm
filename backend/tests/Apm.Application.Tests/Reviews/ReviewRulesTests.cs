using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Reviews;
using Apm.Domain;

namespace Apm.Application.Tests.Reviews;

/// <summary>Content rules of a review (api.md §4). The endpoint tests are in <c>ReviewsTests</c>.</summary>
public sealed class ReviewRulesTests
{
    private static IReadOnlyDictionary<string, string[]> Errors(string decision, string? comment)
        => Assert.Throws<RequestValidationException>(() => ReviewRules.Validate(new ReviewInput(decision, comment))).Errors;

    [Fact]
    public void Decision_names_are_exact()
    {
        Assert.Equal((ReviewDecision.Approved, null), ReviewRules.Validate(new ReviewInput("Approved", null)));
        Assert.Equal((ReviewDecision.Rejected, "No."), ReviewRules.Validate(new ReviewInput("Rejected", "No.")));
        foreach (var decision in new[] { "", "approved", "0", "1", "Approved,Rejected", "Approved ", "Draft" })
        {
            Assert.Equal(["decision"], Errors(decision, "x").Keys);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n")]
    [InlineData("\u00a0\u2003\u3000\u2028")]
    public void Blank_comment_is_an_error_for_a_rejection_and_null_for_an_approval(string? comment)
    {
        Assert.Equal(["comment"], Errors("Rejected", comment).Keys);
        Assert.Null(ReviewRules.Validate(new ReviewInput("Approved", comment)).Comment);
    }

    /// <summary>NEL and the separators U+001C–U+001F are whitespace for .NET but control characters: an error, also on Approved.</summary>
    [Theory]
    [InlineData("\0")]
    [InlineData("\u0085")]
    [InlineData("\u001f")]
    [InlineData("a\u007fb")]
    [InlineData("a\u000bb")]
    public void Control_characters_are_an_error_for_both_decisions(string comment)
    {
        Assert.Equal(["comment"], Errors("Approved", comment).Keys);
        Assert.Equal(["comment"], Errors("Rejected", comment).Keys);
    }

    [Fact]
    public void Text_is_kept_exactly_and_the_limit_is_2000_code_points()
    {
        const string text = "  a\r\n\tb \n";
        Assert.Equal(text, ReviewRules.Validate(new ReviewInput("Approved", text)).Comment);

        var limit = string.Concat(Enumerable.Repeat("🚀", 2000));
        Assert.Equal(limit, ReviewRules.Validate(new ReviewInput("Rejected", limit)).Comment);
        Assert.Equal(["The comment must be at most 2000 characters."], Errors("Rejected", limit + "x")["comment"]);
    }

    [Fact]
    public void Every_error_is_reported()
        => Assert.Equal(["comment", "decision"], Errors("Maybe", "\ud800").Keys.Order(StringComparer.Ordinal));
}
