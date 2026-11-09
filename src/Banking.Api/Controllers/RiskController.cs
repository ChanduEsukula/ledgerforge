using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Banking.Application.Assistant;
using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Application.Observability;
using Banking.Application.Risk;
using Banking.Domain.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Banking.Api.Controllers;

public sealed record SimulateCardTransactionHttpRequest(
    decimal Amount,
    int CreditCard,
    int Remote,
    int Hour,
    double Distance,
    string? MerchantDescriptor = null);

public sealed record ExplainRiskAssessmentHttpRequest(
    string? Question = null);

[ApiController]
[Authorize(Policy = "CustomerOnly")]
[Route("api/v1/risk")]
public sealed class RiskController(
    IPaymentRiskAssessmentService riskService,
    OperationContext operationContext) : ControllerBase
{
    [HttpPost("evaluate-features")]
    [ProducesResponseType<CardSimModelEvaluationResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public IActionResult EvaluateFeatures(CardSimTransactionFeatures request)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("risk.evaluate_features");

        try
        {
            var result = riskService.EvaluateAdvisoryFeatures(request);
            return Ok(result);
        }
        catch (ArgumentException exception)
        {
            return Problem(
                title: "Invalid request",
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPost("simulated-card-transactions")]
    [ProducesResponseType<SimulatedCardTransactionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> SimulateCardTransaction(
        SimulateCardTransactionHttpRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("risk.simulate_card_transaction");

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Problem(
                title: "Missing Idempotency-Key",
                detail: "The Idempotency-Key header is required for simulated card transactions.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            var response = await riskService.SimulateCardTransactionAsync(
                new SimulateCardTransactionCommand(
                    request.Amount,
                    request.CreditCard,
                    request.Remote,
                    request.Hour,
                    request.Distance,
                    request.MerchantDescriptor,
                    idempotencyKey,
                    GetUserId(),
                    UserRoles.Customer),
                cancellationToken);

            return StatusCode(StatusCodes.Status201Created, response);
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

    [HttpGet("simulated-card-transactions/reconcile")]
    [ProducesResponseType<SimulatedCardTransactionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReconcileSimulatedCardTransaction(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("risk.reconcile_simulated_card_transaction");

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Problem(
                title: "Missing Idempotency-Key",
                detail: "The Idempotency-Key header is required to reconcile a simulated card transaction.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            var response = await riskService.ReconcileSimulatedCardTransactionAsync(
                GetUserId(),
                idempotencyKey,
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
        catch (NotFoundException exception)
        {
            return Problem(
                title: "Not found",
                detail: exception.Message,
                statusCode: StatusCodes.Status404NotFound);
        }
    }

    [HttpGet("assessments")]
    [ProducesResponseType<IReadOnlyList<PaymentRiskAssessmentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMyAssessments(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("risk.get_my_assessments");

        var items = await riskService.GetCustomerAssessmentsAsync(GetUserId(), cancellationToken);
        return Ok(items);
    }

    [HttpGet("assessments/{operationId:guid}")]
    [ProducesResponseType<PaymentRiskAssessmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAssessmentByOperationId(
        Guid operationId,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("risk.get_assessment_by_operation");

        try
        {
            var dto = await riskService.GetAssessmentByOperationIdAsync(
                GetUserId(),
                UserRoles.Customer,
                operationId,
                cancellationToken);
            return Ok(dto);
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
    }

    [HttpPost("assessments/{operationId:guid}/explain")]
    [ProducesResponseType<AssistantMessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExplainAssessment(
        Guid operationId,
        ExplainRiskAssessmentHttpRequest? request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("risk.explain_assessment");

        try
        {
            var response = await riskService.ExplainAssessmentEvidenceAsync(
                GetUserId(),
                operationId,
                request?.Question,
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
