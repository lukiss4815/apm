using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Microsoft.AspNetCore.Diagnostics;

namespace Apm.Api.Errors;

/// <summary>The single exception → ProblemDetails mapper (api.md §6). Never exposes exception messages of unexpected errors.</summary>
public sealed partial class ApiExceptionHandler(ProblemWriter problemWriter, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        switch (exception)
        {
            case BadHttpRequestException badRequest:
                // Kestrel limits (413 MaxRequestBodySize) and other malformed requests.
                var code = badRequest.StatusCode == StatusCodes.Status413PayloadTooLarge
                    ? ErrorCodes.PayloadTooLarge
                    : ErrorCatalog.DefaultCodeFor(badRequest.StatusCode);
                LogBadRequest(logger, badRequest.StatusCode);
                await problemWriter.WriteAsync(httpContext, badRequest.StatusCode, code);
                return true;

            case RequestValidationException validation:
                await problemWriter.WriteAsync(
                    httpContext, StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, validation.Message, validation.Errors);
                return true;

            case DatabaseGuardConflictException guard when ErrorCatalog.IsKnown(guard.Code):
                // A trigger caught a race the Application check could not see (api.md §6.2): 409, logged as a warning.
                LogGuardConflict(logger, guard.TriggerFunction, guard.Code, guard);
                await problemWriter.WriteAsync(httpContext, ErrorCatalog.StatusOf(guard.Code), guard.Code, guard.Message);
                return true;

            case AppException app when ErrorCatalog.IsKnown(app.Code):
                if (app.Code is ErrorCodes.AnsibleServiceUnavailable or ErrorCodes.AnsibleServiceTimeout)
                {
                    // Contract response ServiceUnavailable carries Retry-After (openapi.yaml, ansible-integration.md §7.2).
                    httpContext.Response.Headers.RetryAfter = ErrorCatalog.ToolingRetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await problemWriter.WriteAsync(httpContext, ErrorCatalog.StatusOf(app.Code), app.Code, app.Message);
                return true;

            case AppException unknown:
                // A code outside the contract is a bug: never send it (or its message) to the client.
                LogUnknownCode(logger, unknown.Code, unknown);
                await problemWriter.WriteAsync(httpContext, StatusCodes.Status500InternalServerError, ErrorCodes.InternalError);
                return true;

            default:
                LogUnhandled(logger, exception);
                await problemWriter.WriteAsync(httpContext, StatusCodes.Status500InternalServerError, ErrorCodes.InternalError);
                return true;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Rejected a bad request with status {StatusCode}.")]
    private static partial void LogBadRequest(ILogger logger, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database trigger {TriggerFunction} rejected a write that passed the application checks (concurrent change); answered with {Code}.")]
    private static partial void LogGuardConflict(ILogger logger, string triggerFunction, string code, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "AppException with error code '{Code}' that is not in the contract's ErrorCode catalog.")]
    private static partial void LogUnknownCode(ILogger logger, string code, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception.")]
    private static partial void LogUnhandled(ILogger logger, Exception exception);
}
