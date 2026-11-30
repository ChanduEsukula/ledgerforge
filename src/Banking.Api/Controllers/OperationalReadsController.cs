using System.IdentityModel.Tokens.Jwt;
using Banking.Application.Observability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Banking.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1")]
public sealed class OperationalReadsController(IOperationalReadService reads) : ControllerBase
{
    [HttpGet("transfers")]
    [ProducesResponseType<PageResult<TransferHistoryItem>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Transfers([FromQuery] Guid? accountId, [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await reads.TransfersAsync(UserId, Role, accountId, from, to, page, pageSize, cancellationToken));
    }
    [Authorize(Policy = "AdminOnly")]
    [HttpGet("outbox")]
    [ProducesResponseType<PageResult<DeliveryStatus>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Outbox([FromQuery] string? status, [FromQuery] Guid? correlationId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await reads.OutboxAsync(status, correlationId, page, pageSize, cancellationToken));
    }
    [Authorize(Policy = "AdminOnly")]
    [EnableRateLimiting("InvestigationLimiter")]
    [HttpPost("outbox/{messageId:guid}/replay")]
    [ProducesResponseType<DeliveryStatus>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReplayOutbox(Guid messageId, CancellationToken cancellationToken = default)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await reads.ReplayFailedOutboxMessageAsync(messageId, UserId, cancellationToken));
    }
    [HttpGet("accounts/{accountId:guid}/audit")]
    [ProducesResponseType<PageResult<AccountAuditEvent>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Audit(Guid accountId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await reads.AuditAsync(accountId, UserId, Role, page, pageSize, cancellationToken));
    }
    private Guid UserId => Guid.Parse(User.FindFirst(JwtRegisteredClaimNames.Sub)!.Value);
    private string Role => User.FindFirst("role")!.Value;
}
