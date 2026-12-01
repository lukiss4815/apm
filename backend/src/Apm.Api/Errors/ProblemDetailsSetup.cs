using System.Diagnostics;
using Apm.Application.Common.Errors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace Apm.Api.Errors;

/// <summary>Every error source produces ProblemDetails with <c>code</c> and <c>traceId</c> (api.md §6.1).</summary>
public static class ProblemDetailsSetup
{
    public const string CodeKey = "code";
    public const string TraceIdKey = "traceId";
    public const string ErrorsKey = "errors";

    public static IServiceCollection AddApmProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context => Customize(context.HttpContext, context.ProblemDetails));
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddSingleton<ProblemWriter>();
        return services;
    }

    public static IMvcBuilder AddApmModelValidation(this IMvcBuilder mvc)
    {
        // Attribute errors are keyed by JSON names (tasks[0].name), not C# names (Tasks[0].Name).
        mvc.AddMvcOptions(options =>
        {
            options.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider());

            // Free-form JSON (task params) is checked by level 1, not walked by the model validator; [Required] on the
            // property itself still applies.
            options.ModelMetadataDetailsProviders.Add(new SuppressChildValidationMetadataProvider(typeof(System.Text.Json.Nodes.JsonNode)));
        });
        mvc.ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = CreateValidationResponse);
        return mvc;
    }

    /// <summary>Adds <c>traceId</c>, a default <c>code</c> from the status, the matching <c>type</c> and title.</summary>
    public static void Customize(HttpContext httpContext, ProblemDetails problem)
    {
        var status = problem.Status ?? httpContext.Response.StatusCode;
        problem.Status = status;

        if (!problem.Extensions.TryGetValue(CodeKey, out var codeValue) || codeValue is not string code || code.Length == 0)
        {
            code = ErrorCatalog.DefaultCodeFor(status);
            problem.Extensions[CodeKey] = code;
            problem.Title = ErrorCatalog.TitleOf(code);
        }

        problem.Type = ErrorCatalog.TypeBaseUri + code;
        problem.Title ??= ErrorCatalog.TitleOf(code);
        problem.Extensions[TraceIdKey] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        // Never leak exception details (the developer exception handler may add them in Development).
        problem.Extensions.Remove("exception");
    }

    private static IActionResult CreateValidationResponse(ActionContext context)
    {
        var bodyParameters = context.ActionDescriptor.Parameters
            .Where(p => p.BindingInfo?.BindingSource == BindingSource.Body)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var parameterErrors = new List<string>();

        foreach (var (key, entry) in context.ModelState)
        {
            if (entry.Errors.Count == 0)
            {
                continue;
            }

            var messages = entry.Errors.Select(e => string.IsNullOrEmpty(e.ErrorMessage) ? "The value is invalid." : e.ErrorMessage);

            // "The request field is required." is keyed by the C# parameter name – never exposed as a key.
            if (bodyParameters.Contains(key))
            {
                parameterErrors.AddRange(messages);
                continue;
            }

            var normalized = NormalizeKey(key);
            if (!errors.TryGetValue(normalized, out var list))
            {
                errors[normalized] = list = [];
            }

            list.AddRange(messages);
        }

        if (errors.Count == 0 && parameterErrors.Count > 0)
        {
            errors[string.Empty] = parameterErrors;
        }

        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateProblemDetails(context.HttpContext, StatusCodes.Status400BadRequest, ErrorCatalog.TitleOf(ErrorCodes.ValidationFailed));
        problem.Extensions[CodeKey] = ErrorCodes.ValidationFailed;
        problem.Type = ErrorCatalog.TypeBaseUri + ErrorCodes.ValidationFailed;
        problem.Extensions[ErrorsKey] = errors.ToDictionary(e => e.Key, e => e.Value.Distinct().ToArray(), StringComparer.Ordinal);

        return new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status400BadRequest,
            ContentTypes = { "application/problem+json" },
        };
    }

    /// <summary><c>$</c> → <c>""</c> (body as a whole), <c>$.tasks[0].position</c> → <c>tasks[0].position</c>.</summary>
    public static string NormalizeKey(string key)
    {
        if (key == "$")
        {
            return string.Empty;
        }

        if (key.StartsWith("$.", StringComparison.Ordinal))
        {
            return key[2..];
        }

        return key.StartsWith('$') ? key[1..] : key;
    }
}
