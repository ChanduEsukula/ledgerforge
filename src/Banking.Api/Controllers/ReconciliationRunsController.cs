using System.IdentityModel.Tokens.Jwt;
using Banking.Application.Ledger;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Banking.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("InvestigationLimiter")]
[Route("api/v1/ledger/reconciliation-runs")]
public sealed class ReconciliationRunsController(IReconciliationHistoryService history) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ReconciliationRun>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Run(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var run = await history.RunAsync(Guid.Parse(User.FindFirst(JwtRegisteredClaimNames.Sub)!.Value), cancellationToken);
        return Created($"/api/v1/ledger/reconciliation-runs/{run.Id:D}", run);
    }
    [HttpGet]
    [ProducesResponseType<PagedReconciliationRuns>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await history.ListAsync(page, pageSize, cancellationToken));
    }
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ReconciliationRun>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await history.GetAsync(id, cancellationToken));
    }
}
