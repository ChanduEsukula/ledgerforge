using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Banking.Application.Exceptions;
using Banking.Application.Ledger;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Banking.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/ledger")]
public sealed class LedgerController(ILedgerQueryService ledgerQueryService) : ControllerBase
{
    [HttpGet("accounts/{accountId:guid}/entries")]
    [ProducesResponseType<PagedLedgerAccountEntriesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAccountEntries(
        Guid accountId,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await ledgerQueryService.GetAccountEntriesAsync(
                new GetLedgerAccountEntriesQuery(
                    accountId,
                    from,
                    to,
                    page,
                    pageSize,
                    GetUserId(),
                    GetRole()),
                cancellationToken);

            return Ok(response);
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

    [HttpGet("journal-entries/{journalEntryId:guid}")]
    [ProducesResponseType<JournalEntryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetJournalEntryById(
        Guid journalEntryId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await ledgerQueryService.GetJournalEntryByIdAsync(
                new GetJournalEntryByIdQuery(
                    journalEntryId,
                    GetUserId(),
                    GetRole()),
                cancellationToken);

            return Ok(response);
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

    // Only administrators can access global financial reconciliation
    // and trial-balance reports.
    [Authorize(Policy = "AdminOnly")]
    [HttpGet("reconciliation")]
    [HttpGet("trial-balance")]
    [ProducesResponseType<LedgerReconciliationReport>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetReconciliation(
        CancellationToken cancellationToken = default)
    {
        var report = await ledgerQueryService.VerifyReconciliationAsync(
            cancellationToken);

        return Ok(report);
    }

    private Guid GetUserId()
    {
        var sub = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(sub, out var userId)
            ? userId
            : throw new InvalidOperationException(
                "Authenticated user id claim is missing or invalid.");
    }

    private string GetRole()
    {
        return User.FindFirst("role")?.Value
            ?? User.FindFirst(ClaimTypes.Role)?.Value
            ?? throw new InvalidOperationException(
                "Authenticated user role claim is missing.");
    }
}
