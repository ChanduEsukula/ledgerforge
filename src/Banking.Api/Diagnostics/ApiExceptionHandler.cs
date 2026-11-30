using Banking.Application.Exceptions;
using Banking.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Banking.Api.Diagnostics;

public sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title) = exception switch
        {
            ArgumentException or InvalidMoneyAmountException => (400, "Invalid request"),
            ForbiddenException => (403, "Forbidden"),
            NotFoundException => (404, "Not found"),
            ConflictException or IdempotencyConflictException or ConcurrencyConflictException or DomainException => (409, "Conflict"),
            _ => (500, "An unexpected error occurred")
        };
        // Retain diagnostic identity without exporting SQL, connection strings or payloads.
        if (status == 500)
            logger.LogError("Request failed with {ExceptionType}; request {RequestId}", exception.GetType().Name, http.TraceIdentifier);
        http.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = status == 500 ? null : exception.Message,
                Extensions = { ["requestId"] = http.TraceIdentifier }
            }
        });
    }
}
