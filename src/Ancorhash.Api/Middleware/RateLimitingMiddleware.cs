using Ancorhash.Api.Contracts;
using Ancorhash.Api.Functions;
using Ancorhash.Api.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging;

namespace Ancorhash.Api.Middleware;

/// <summary>
/// Rate limiting per IP sulla demo pubblica, /api/v1/demo/notarize (finestra
/// fissa: max 5 richieste al minuto). Difesa anti-draining del relayer: il limite
/// scatta PRIMA che la function venga eseguita, quindi prima di qualsiasi
/// chiamata a Cloudflare o al nodo RPC. Gli endpoint delle integrazioni hanno
/// invece un limite per chiave API, in <see cref="ApiKeyGate"/>; /api/v1/demo/chains
/// non ne ha, perché legge solo la configurazione.
/// </summary>
public sealed class RateLimitingMiddleware(
    FixedWindowRateLimiter rateLimiter,
    ILogger<RateLimitingMiddleware> logger) : IFunctionsWorkerMiddleware
{
    private const int MaxRequestsPerWindow = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>True per i percorsi soggetti al limite per IP: solo l'ancoraggio della demo.</summary>
    public static bool AppliesTo(PathString path) =>
        path.StartsWithSegments(DemoNotarizeFunction.EndpointPath, StringComparison.OrdinalIgnoreCase);

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        var httpContext = context.GetHttpContext();
        if (httpContext is null || !AppliesTo(httpContext.Request.Path))
        {
            await next(context);
            return;
        }

        var clientIp = ClientIpResolver.Resolve(httpContext);
        if (!rateLimiter.TryAcquire($"demo-ip:{clientIp}", MaxRequestsPerWindow, Window, out var retryAfter))
        {
            logger.LogWarning(
                "Rate limit superato sulla demo per IP {ClientIp} ({MaxRequests} req/{WindowSeconds}s)",
                clientIp, MaxRequestsPerWindow, Window.TotalSeconds);
            httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            httpContext.Response.Headers.RetryAfter = FixedWindowRateLimiter.ToRetryAfterHeader(retryAfter);
            await httpContext.Response.WriteAsJsonAsync(
                new ApiErrorResponse
                {
                    Detail = "Troppe richieste di notarizzazione. Riprova tra un minuto.",
                },
                context.CancellationToken);
            return;
        }

        await next(context);
    }
}
