using System.IdentityModel.Tokens.Jwt;
using Banking.Application.Transfers;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Banking.Api.Controllers;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[Route("api/v1/transfers/{transferId:guid}/reversal")]
public sealed class TransferReversalsController(ITransferReversalService reversals) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<TransferReversalResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reverse(Guid transferId, ReverseTransferRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var response = await reversals.ReverseAsync(new ReverseTransferCommand(transferId, request.Reason,
            idempotencyKey ?? string.Empty, Guid.Parse(User.FindFirst(JwtRegisteredClaimNames.Sub)!.Value), "Admin"), cancellationToken);
        return Created($"/api/v1/transfers/{transferId:D}/reversal", response);
    }

    [HttpGet]
    [ProducesResponseType<TransferReversalResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid transferId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await reversals.GetAsync(transferId, cancellationToken));
    }
}

public sealed record ReverseTransferRequest(string Reason);

public sealed class ReverseTransferRequestValidator : AbstractValidator<ReverseTransferRequest>
{
    public ReverseTransferRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(280);
}
