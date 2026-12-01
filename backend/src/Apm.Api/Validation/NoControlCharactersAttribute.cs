using System.ComponentModel.DataAnnotations;

namespace Apm.Api.Validation;

/// <summary>
/// Query text without control characters (api.md §3 step 2: an invalid query value is 400). A search term never needs
/// them, and NUL cannot be sent to PostgreSQL at all (it would surface as a 500).
/// </summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property)]
public sealed class NoControlCharactersAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is not string text || !text.Any(char.IsControl);
}
