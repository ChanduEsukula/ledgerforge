using System.Text;
using System.Text.Json;
using Banking.Api.Ml;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Banking.Api.Controllers;

[ApiController]
[Authorize]
[EnableRateLimiting("MlProxyLimiter")]
[Route("api/v1/ml")]
public sealed class MlProxyController(
    IMlProxyClient mlProxyClient,
    IOptions<MlServiceOptions> mlOptions) : ControllerBase
{
    [HttpGet("evaluation-artifacts")]
    public async Task<IActionResult> GetEvaluationArtifacts(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var result = await mlProxyClient.ForwardGetAsync("api/v1/ml/evaluation-artifacts", cancellationToken);
        return ToContentResult(result);
    }

    [HttpPost("fraud/predict")]
    [RequestSizeLimit(32_768)]
    public Task<IActionResult> PredictFraud(CancellationToken cancellationToken) =>
        ForwardJsonPostAsync("api/v1/ml/fraud/predict", cancellationToken);

    [HttpPost("anomaly/predict")]
    [RequestSizeLimit(32_768)]
    public Task<IActionResult> PredictAnomaly(CancellationToken cancellationToken) =>
        ForwardJsonPostAsync("api/v1/ml/anomaly/predict", cancellationToken);

    private async Task<IActionResult> ForwardJsonPostAsync(string upstreamPath, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        var maxBytes = mlOptions.Value.GetClampedMaxRequestBodyBytes();
        if (Request.ContentLength is long declaredLength && declaredLength > maxBytes)
        {
            return Problem(
                title: "Payload too large",
                detail: $"ML inference request body exceeds the {maxBytes}-byte limit.",
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        string body;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
        {
            body = await reader.ReadToEndAsync(cancellationToken);
        }

        if (Encoding.UTF8.GetByteCount(body) > maxBytes)
        {
            return Problem(
                title: "Payload too large",
                detail: $"ML inference request body exceeds the {maxBytes}-byte limit.",
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return Problem(
                title: "Invalid request body",
                detail: "A JSON object payload is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Problem(
                    title: "Invalid request body",
                    detail: "ML inference request payload must be a JSON object.",
                    statusCode: StatusCodes.Status400BadRequest);
            }
        }
        catch (JsonException)
        {
            return Problem(
                title: "Invalid JSON payload",
                detail: "ML inference request body could not be parsed as valid JSON.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = await mlProxyClient.ForwardPostJsonAsync(upstreamPath, body, cancellationToken);
        return ToContentResult(result);
    }

    private static ContentResult ToContentResult(MlProxyResult result) =>
        new()
        {
            StatusCode = result.StatusCode,
            Content = result.Body,
            ContentType = result.ContentType
        };
}
