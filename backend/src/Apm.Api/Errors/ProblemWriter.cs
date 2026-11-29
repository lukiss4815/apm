using Microsoft.AspNetCore.Mvc;

namespace Apm.Api.Errors;

/// <summary>Writes a ProblemDetails response through <see cref="IProblemDetailsService"/> (so code and traceId are added).</summary>
public sealed class ProblemWriter(IProblemDetailsService problemDetailsService)
{
    public async Task WriteAsync(
        HttpContext context,
        int status,
        string code,
        string? detail = null,
        IReadOnlyDictionary<string, string[]>? errors = null)
    {
        context.Response.StatusCode = status;
        var problem = new ProblemDetails
        {
            Status = status,
            Title = ErrorCatalog.TitleOf(code),
            Detail = detail,
            Extensions = { [ProblemDetailsSetup.CodeKey] = code },
        };
        if (errors is not null)
        {
            problem.Extensions[ProblemDetailsSetup.ErrorsKey] = errors;
        }

        var written = await problemDetailsService.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem });
        if (!written)
        {
            // The client's Accept header rules out JSON; the contract still requires the problem body.
            ProblemDetailsSetup.Customize(context, problem);
            await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
        }
    }
}
