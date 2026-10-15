using Banking.Application.Demo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Banking.Api.Controllers;

[ApiController]
[Route("api/v1/demo/sessions")]
public sealed class DemoSessionsController(IDemoSessionService sessions) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost]
    [ProducesResponseType<DemoSessionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var session = await sessions.ProvisionAsync(
            HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown", cancellationToken);
        return session is null
            ? Problem(title: "Demo provisioning limit reached", statusCode: StatusCodes.Status429TooManyRequests)
            : StatusCode(StatusCodes.Status201Created, session);
    }
}
