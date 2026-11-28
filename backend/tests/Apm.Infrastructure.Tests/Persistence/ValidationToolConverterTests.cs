using Apm.Domain;
using Apm.Infrastructure.Persistence.Configurations;

namespace Apm.Infrastructure.Tests.Persistence;

/// <summary>The ValidationTool converter maps exactly the schema values and fails loudly on anything else.</summary>
public sealed class ValidationToolConverterTests
{
    [Theory]
    [InlineData(ValidationTool.SyntaxCheck, "syntax-check")]
    [InlineData(ValidationTool.AnsibleLint, "ansible-lint")]
    public void Known_values_round_trip(ValidationTool tool, string text)
    {
        var converter = MappingExtensions.ValidationToolConverter;

        Assert.Equal(text, converter.ConvertToProvider(tool));
        Assert.Equal(tool, converter.ConvertFromProvider(text));
    }

    [Theory]
    [InlineData("ansible_lint")]
    [InlineData("Ansible-Lint")]
    [InlineData("")]
    [InlineData("yamllint")]
    public void Unknown_stored_value_throws(string text)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => MappingExtensions.ValidationToolConverter.ConvertFromProvider(text));
        Assert.Contains($"'{text}'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_enum_member_throws()
    {
        Assert.Throws<InvalidOperationException>(() => MappingExtensions.ValidationToolConverter.ConvertToProvider((ValidationTool)99));
    }

    [Fact]
    public void Every_enum_member_has_a_text_value()
    {
        Assert.All(Enum.GetValues<ValidationTool>(), tool => Assert.NotEmpty(MappingExtensions.ValidationToolToText(tool)));
    }
}
