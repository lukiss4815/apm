namespace Apm.Application.Common.Exceptions;

/// <summary>
/// An expected application error with a contract <see cref="Errors.ErrorCodes">error code</see>. The API maps it to
/// ProblemDetails; <see cref="Exception.Message"/> becomes the safe, human-readable <c>detail</c>.
/// </summary>
public class AppException(string code, string message, Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
}
