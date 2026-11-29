using Apm.Application.Common.Errors;

namespace Apm.Application.Common.Exceptions;

/// <summary>
/// 400 <c>validation_failed</c> found by the Application layer. <see cref="Errors"/> is keyed by camelCase JSON paths of
/// the request body (api.md §6), e.g. <c>name</c>.
/// </summary>
public sealed class RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
    : AppException(ErrorCodes.ValidationFailed, "One or more fields are invalid.")
{
    public RequestValidationException(string key, string message)
        : this(new Dictionary<string, string[]>(StringComparer.Ordinal) { [key] = [message] })
    {
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
