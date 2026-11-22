using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Options;

namespace Banking.Api.Ml;

public sealed record MlProxyResult(
    int StatusCode,
    string Body,
    string ContentType);

public interface IMlProxyClient
{
    Task<MlProxyResult> ForwardGetAsync(string relativePath, CancellationToken cancellationToken);

    Task<MlProxyResult> ForwardPostJsonAsync(string relativePath, string jsonBody, CancellationToken cancellationToken);
}

public sealed class MlProxyClient(
    HttpClient httpClient,
    IOptions<MlServiceOptions> options,
    ILogger<MlProxyClient> logger) : IMlProxyClient
{
    private static readonly IReadOnlySet<string> AllowedPaths = new HashSet<string>(StringComparer.Ordinal)
    {
        "api/v1/ml/evaluation-artifacts",
        "api/v1/ml/fraud/predict",
        "api/v1/ml/anomaly/predict"
    };

    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMilliseconds(750),
        TimeSpan.FromMilliseconds(1500),
        TimeSpan.FromMilliseconds(2500)
    ];

    public Task<MlProxyResult> ForwardGetAsync(string relativePath, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, relativePath, null, cancellationToken);

    public Task<MlProxyResult> ForwardPostJsonAsync(string relativePath, string jsonBody, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, relativePath, jsonBody, cancellationToken);

    private async Task<MlProxyResult> SendAsync(
        HttpMethod method,
        string relativePath,
        string? jsonBody,
        CancellationToken cancellationToken)
    {
        var normalizedPath = relativePath.TrimStart('/');
        if (!AllowedPaths.Contains(normalizedPath))
        {
            throw new ArgumentException("Requested ML route is not allow-listed.", nameof(relativePath));
        }

        var cfg = options.Value;
        if (!cfg.TryGetValidatedBaseUri(out var baseUri) || baseUri is null)
        {
            return new MlProxyResult(
                StatusCodes.Status503ServiceUnavailable,
                """{"title":"ML inference service unavailable","status":503,"detail":"ML inference service is not configured. Financial operations remain unaffected."}""",
                "application/problem+json");
        }

        var targetUri = new Uri(baseUri, normalizedPath);
        var maxRetries = cfg.GetClampedMaxRetryAttempts();
        var perAttemptTimeout = TimeSpan.FromSeconds(cfg.GetClampedTimeoutSeconds());

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(perAttemptTimeout);

            using var request = new HttpRequestMessage(method, targetUri);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            if (!string.IsNullOrWhiteSpace(cfg.ApiKey))
            {
                request.Headers.TryAddWithoutValidation("X-API-Key", cfg.ApiKey.Trim());
            }

            if (jsonBody is not null)
            {
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            }

            try
            {
                using var response = await httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseContentRead,
                    attemptCts.Token);

                var statusCode = (int)response.StatusCode;

                // Retry transient cold-start or gateway statuses before failing open/advisory.
                if (IsTransientStatus(response.StatusCode) && attempt < maxRetries)
                {
                    logger.LogWarning(
                        "ML proxy received transient HTTP {StatusCode} on {Path} (attempt {Attempt}/{MaxAttempts}); retrying for cold start.",
                        statusCode,
                        normalizedPath,
                        attempt + 1,
                        maxRetries + 1);
                    await DelayBeforeRetryAsync(attempt, cancellationToken);
                    continue;
                }

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    logger.LogError(
                        "ML proxy upstream rejected server credentials with HTTP {StatusCode} on {Path}.",
                        statusCode,
                        normalizedPath);
                    return new MlProxyResult(
                        StatusCodes.Status502BadGateway,
                        """{"title":"ML service authentication error","status":502,"detail":"The internal ML inference service rejected server authentication."}""",
                        "application/problem+json");
                }

                if (statusCode >= 500)
                {
                    logger.LogWarning(
                        "ML proxy upstream returned HTTP {StatusCode} on {Path}.",
                        statusCode,
                        normalizedPath);
                    return new MlProxyResult(
                        StatusCodes.Status503ServiceUnavailable,
                        """{"title":"ML inference service temporarily unavailable","status":503,"detail":"The advisory ML inference service is currently unavailable or warming up. Financial operations remain unaffected."}""",
                        "application/problem+json");
                }

                var responseBody = await response.Content.ReadAsStringAsync(attemptCts.Token);
                var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/json";
                return new MlProxyResult(statusCode, responseBody, contentType);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt < maxRetries)
                {
                    logger.LogWarning(
                        "ML proxy timed out on {Path} (attempt {Attempt}/{MaxAttempts}); retrying for cold start.",
                        normalizedPath,
                        attempt + 1,
                        maxRetries + 1);
                    await DelayBeforeRetryAsync(attempt, cancellationToken);
                    continue;
                }

                return new MlProxyResult(
                    StatusCodes.Status504GatewayTimeout,
                    """{"title":"ML inference service timed out","status":504,"detail":"The advisory ML inference service timed out while warming up. Financial operations remain unaffected."}""",
                    "application/problem+json");
            }
            catch (HttpRequestException ex)
            {
                if (attempt < maxRetries)
                {
                    logger.LogWarning(
                        ex,
                        "ML proxy transport failure on {Path} (attempt {Attempt}/{MaxAttempts}); retrying.",
                        normalizedPath,
                        attempt + 1,
                        maxRetries + 1);
                    await DelayBeforeRetryAsync(attempt, cancellationToken);
                    continue;
                }

                logger.LogWarning(ex, "ML proxy unreachable on {Path}.", normalizedPath);
                return new MlProxyResult(
                    StatusCodes.Status503ServiceUnavailable,
                    """{"title":"ML inference service unreachable","status":503,"detail":"The advisory ML inference service could not be reached. Financial operations remain unaffected."}""",
                    "application/problem+json");
            }
        }

        return new MlProxyResult(
            StatusCodes.Status503ServiceUnavailable,
            """{"title":"ML inference service unavailable","status":503,"detail":"The advisory ML inference service is temporarily unavailable."}""",
            "application/problem+json");
    }

    private static bool IsTransientStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout
            or HttpStatusCode.RequestTimeout;

    private static Task DelayBeforeRetryAsync(int attempt, CancellationToken cancellationToken)
    {
        var delay = RetryDelays[Math.Min(attempt, RetryDelays.Length - 1)];
        return Task.Delay(delay, cancellationToken);
    }
}
