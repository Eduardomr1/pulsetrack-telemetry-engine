using System.Diagnostics;
using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PulseTrack.Domain.Exceptions;

namespace PulseTrack.Api.Middleware;

public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        var (statusCode, title, errorCode, detail, validationErrors) = exception switch
        {
            ValidationException valEx => (
                StatusCodes.Status400BadRequest,
                "Validation Failed",
                "validation.failed",
                "One or more validation errors occurred.",
                (IDictionary<string, string[]>?)valEx.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray())),

            DomainException domEx => (
                domEx.StatusCode,
                domEx.StatusCode switch
                {
                    404 => "Resource Not Found",
                    409 => "Conflict",
                    422 => "Business Rule Violation",
                    _ => "Domain Error"
                },
                domEx.ErrorCode,
                domEx.Message,
                null),

            JsonException jsonEx => (
                StatusCodes.Status400BadRequest,
                "Malformed JSON",
                "request.invalid_json",
                jsonEx.Message,
                null),

            _ => (
                StatusCodes.Status500InternalServerError,
                "Internal Server Error",
                "server.unexpected_error",
                environment.IsDevelopment() ? exception.Message : "An unexpected telemetry error occurred.",
                null)
        };

        if (statusCode >= 500)
        {
            logger.LogError(exception, "Unhandled error on {Method} {Path} (TraceId: {TraceId})", httpContext.Request.Method, httpContext.Request.Path, traceId);
        }

        ProblemDetails problem = validationErrors is not null
            ? new ValidationProblemDetails(validationErrors)
            {
                Type = $"https://httpstatuses.io/{statusCode}",
                Title = title,
                Status = statusCode,
                Detail = detail,
                Instance = httpContext.Request.Path
            }
            : new ProblemDetails
            {
                Type = $"https://httpstatuses.io/{statusCode}",
                Title = title,
                Status = statusCode,
                Detail = detail,
                Instance = httpContext.Request.Path
            };

        problem.Extensions["traceId"] = traceId;
        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["timestampUtc"] = DateTime.UtcNow;

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(
            problem,
            problem.GetType(),
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
        return true;
    }
}

public sealed class FluentValidationActionFilter(IServiceProvider serviceProvider) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var (_, argument) in context.ActionArguments)
        {
            if (argument is null)
            {
                continue;
            }

            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            if (serviceProvider.GetService(validatorType) is not IValidator validator)
            {
                continue;
            }

            var result = await validator.ValidateAsync(new ValidationContext<object>(argument), context.HttpContext.RequestAborted);
            if (!result.IsValid)
            {
                throw new ValidationException(result.Errors);
            }
        }

        await next();
    }
}
