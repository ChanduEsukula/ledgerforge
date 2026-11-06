using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Banking.Application.Exceptions;
using Banking.Application.Observability;
using Banking.Application.Planning;
using Banking.Domain.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Banking.Api.Controllers;

[ApiController]
[Authorize(Policy = "CustomerOnly")]
[Route("api/v1/planning")]
public sealed class PlanningController(
    ICustomerSpendingPlanningService planningService,
    OperationContext operationContext) : ControllerBase
{
    [HttpGet("spending-summary")]
    [ProducesResponseType<MonthlySpendingSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetSpendingSummary(
        [FromQuery] string? month,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("planning.get_spending_summary");

        try
        {
            var summary = await planningService.GetMonthlySummaryAsync(
                GetUserId(),
                month,
                cancellationToken);
            return Ok(summary);
        }
        catch (ArgumentException exception)
        {
            return Problem(
                title: "Invalid request",
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPut("budgets")]
    [ProducesResponseType<MonthlySpendingSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UpsertBudget(
        UpsertMonthlyBudgetRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("planning.upsert_budget");

        try
        {
            var updated = await planningService.UpsertMonthlyBudgetAsync(
                GetUserId(),
                request.Month,
                request.Category,
                request.MonthlyBudget,
                cancellationToken);
            return Ok(updated);
        }
        catch (ArgumentException exception)
        {
            return Problem(
                title: "Invalid request",
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPut("transactions/{operationId:guid}/category")]
    [ProducesResponseType<MonthlySpendingSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignTransactionCategory(
        Guid operationId,
        AssignTransactionCategoryRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("planning.assign_transaction_category");

        try
        {
            var updated = await planningService.AssignTransactionCategoryAsync(
                GetUserId(),
                operationId,
                request.Category,
                request.Month,
                cancellationToken);
            return Ok(updated);
        }
        catch (ArgumentException exception)
        {
            return Problem(
                title: "Invalid request",
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
        catch (NotFoundException exception)
        {
            return Problem(
                title: "Not found",
                detail: exception.Message,
                statusCode: StatusCodes.Status404NotFound);
        }
    }

    [HttpPost("demo-scenario")]
    [ProducesResponseType<MonthlySpendingSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> LoadDemoScenario(
        LoadFictionalSpendingScenarioRequest? request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("planning.load_demo_scenario");

        try
        {
            var summary = await planningService.LoadFictionalSpendingScenarioAsync(
                GetUserId(),
                request?.Month,
                cancellationToken);
            return Ok(summary);
        }
        catch (ArgumentException exception)
        {
            return Problem(
                title: "Invalid request",
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
        catch (InvalidMoneyAmountException exception)
        {
            return Problem(
                title: "Invalid amount",
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ForbiddenException exception)
        {
            return Problem(
                title: "Forbidden",
                detail: exception.Message,
                statusCode: StatusCodes.Status403Forbidden);
        }
        catch (NotFoundException exception)
        {
            return Problem(
                title: "Not found",
                detail: exception.Message,
                statusCode: StatusCodes.Status404NotFound);
        }
        catch (IdempotencyConflictException exception)
        {
            return Problem(
                title: "Idempotency conflict",
                detail: exception.Message,
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (ConcurrencyConflictException exception)
        {
            return Problem(
                title: "Concurrency conflict",
                detail: exception.Message,
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (InactiveAccountException exception)
        {
            return Problem(
                title: "Inactive account",
                detail: exception.Message,
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (InsufficientFundsException exception)
        {
            return Problem(
                title: "Insufficient funds",
                detail: exception.Message,
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (SameAccountTransferException exception)
        {
            return Problem(
                title: "Invalid transfer",
                detail: exception.Message,
                statusCode: StatusCodes.Status409Conflict);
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
