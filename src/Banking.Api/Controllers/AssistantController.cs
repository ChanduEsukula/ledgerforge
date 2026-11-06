using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Banking.Application.Assistant;
using Banking.Application.Observability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Banking.Api.Controllers;

[ApiController]
[Authorize(Policy = "CustomerOnly")]
[EnableRateLimiting("MoneyAssistantLimiter")]
[Route("api/v1/assistant")]
public sealed class AssistantController(
    ICustomerMoneyAssistant assistant,
    OperationContext operationContext) : ControllerBase
{
    [HttpPost("messages")]
    [ProducesResponseType<AssistantMessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> SendMessage(
        AssistantMessageRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("assistant.message");

        try
        {
            var response = await assistant.RespondAsync(
                GetUserId(),
                request.Message,
                request.History,
                cancellationToken);

            return Ok(response);
        }
        catch (ArgumentException exception)
        {
            return Problem(
                title: "Invalid request",
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
        catch (MoneyAssistantUnavailableException exception)
        {
            return Problem(
                title: "Money assistant unavailable",
                detail: exception.Message,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private Guid GetUserId()
    {
        var sub = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(sub, out var userId)
            ? userId
            : throw new InvalidOperationException("Authenticated user id claim is missing or invalid.");
    }
}
