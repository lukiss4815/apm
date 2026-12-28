using Apm.Application.Features.Playbooks.Validation;

namespace Apm.Application.Tests.Playbooks;

/// <summary>
/// #41: the host group description has the rules of a playbook description with a limit of 500 code points. Over HTTP the
/// JSON reader already refuses an unpaired surrogate, so that rule is only visible here.
/// </summary>
public sealed class HostGroupDescriptionRuleTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("First\r\nsecond\tline\n")]
    public void Valid_descriptions(string? description) => Assert.Null(TextRules.CheckHostGroupDescription(description));

    [Theory]
    [InlineData("x")]
    [InlineData("🚀")]
    public void At_most_500_code_points(string character)
    {
        Assert.Null(TextRules.CheckHostGroupDescription(string.Concat(Enumerable.Repeat(character, 500))));
        Assert.Equal(
            "The description must be at most 500 characters.",
            TextRules.CheckHostGroupDescription(string.Concat(Enumerable.Repeat(character, 501))));
    }

    [Theory]
    [InlineData(0x0000)]
    [InlineData(0x001B)]
    [InlineData(0x0085)]
    [InlineData(0xD800)] // unpaired surrogates, built at run time: they do not survive as theory data
    [InlineData(0xDC00)]
    public void Control_characters_and_unpaired_surrogates_are_errors(int unit) =>
        Assert.NotNull(TextRules.CheckHostGroupDescription($"a{(char)unit}b"));
}
