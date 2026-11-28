using Microsoft.Extensions.Options;

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>Asserts that starting the API host fails with an <see cref="OptionsValidationException"/> for the given options type.</summary>
public static class StartupFailure
{
    public static OptionsValidationException AssertOptionsInvalid<TOptions>(ApiFactory factory)
    {
        var exception = Record.Exception(() => factory.Server);
        Assert.NotNull(exception);
        var validation = Unwrap(exception);
        Assert.True(validation is not null, $"Expected an OptionsValidationException, got: {exception}");
        Assert.Equal(typeof(TOptions), validation.OptionsType);
        return validation;
    }

    private static OptionsValidationException? Unwrap(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
        {
            if (e is OptionsValidationException ove)
            {
                return ove;
            }

            if (e is AggregateException aggregate && aggregate.InnerExceptions.Select(Unwrap).FirstOrDefault(x => x is not null) is { } inner)
            {
                return inner;
            }
        }

        return null;
    }
}
