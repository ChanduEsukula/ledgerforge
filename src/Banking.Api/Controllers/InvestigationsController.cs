using Banking.Application.Exceptions;
using Banking.Application.Investigations;
using Banking.Application.Observability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Banking.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("InvestigationLimiter")]
[Route("api/v1/investigations")]
public sealed class InvestigationsController(
    ITransferInvestigator investigator,
    OperationContext operationContext) : ControllerBase
{
    [HttpPost("transfers/{transferId:guid}")]
    [ProducesResponseType<InvestigationReport>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> InvestigateTransfer(
        Guid transferId,
        InvestigateTransferRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("investigation.transfer");
        operationContext.SetOperation(transferId);

        try
        {
            var report = await investigator.InvestigateAsync(
                transferId,
                request.Question,
                cancellationToken);

            return Ok(report);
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
        catch (InvestigationUnavailableException exception)
        {
            return Problem(
                title: "Investigation unavailable",
                detail: exception.Message,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    [HttpGet("transfers/{transferId:guid}/evidence")]
    [ProducesResponseType<TransferEvidenceBundle>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTransferEvidence(
        Guid transferId,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        using var activity = operationContext.StartOperationActivity("investigation.transfer_evidence");
        operationContext.SetOperation(transferId);

        try
        {
            var bundle = await investigator.GetEvidenceBundleAsync(transferId, cancellationToken);
            return Ok(bundle);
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
}
