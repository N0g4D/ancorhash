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
/// chiamata a Cloudflare o al nodo RPC. L'indirizzo è quello che dà
/// <see cref="ClientIpResolver"/>: della connessione, o dell'intestazione che scrive
/// la piattaforma (Demo:ClientAddressHeader). Un IPv6 conta per il suo /64
/// (<see cref="ClientAddress.Partition"/>). Il tetto della demo per tutta
/// la giornata, che vale per tutti gli indirizzi insieme, è nella sua function, dopo
/// Turnstile (<see cref="DemoNotarizeFunction"/>). Gli endpoint delle integrazioni
/// hanno invece un limite per chiave API, in <see cref="ApiKeyGate"/>;
/// /api/v1/demo/chains non ne ha, perché legge solo la configurazione.
/// </summary>
public sealed class RateLimitingMiddleware(
    FixedWindowRateLimiter rateLimiter,
    ClientIpResolver clientIpResolver,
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

        var client = clientIpResolver.Resolve(httpContext, out var headerGaveNoAddress);
        if (headerGaveNoAddress)
        {
            // Se la piattaforma smette di scrivere l'intestazione, il limite torna a
            // contare tutti insieme: questa riga serve ad accorgersene. Dell'intestazione
            // il nome, che viene dalla configurazione, e mai il valore, che può essere
            // qualunque cosa abbia scritto chi chiama.
            logger.LogWarning(
                "Demo:ClientAddressHeader: l'intestazione {ClientAddressHeader} manca o non è un indirizzo solo, quindi vale l'indirizzo della connessione, {ClientIp}",
                clientIpResolver.HeaderName, client.ToString());
        }

        if (!rateLimiter.TryAcquire($"demo-ip:{client.Partition}", MaxRequestsPerWindow, Window, out var retryAfter))
        {
            // Nel log l'indirizzo completo, non la partizione: serve a riconoscere il client.
            logger.LogWarning(
                "Rate limit superato sulla demo per IP {ClientIp} ({MaxRequests} req/{WindowSeconds}s)",
                client.ToString(), MaxRequestsPerWindow, Window.TotalSeconds);
            httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            httpContext.Response.Headers.RetryAfter = FixedWindowRateLimiter.ToRetryAfterHeader(retryAfter);
            await httpContext.Response.WriteAsJsonAsync(
                new ApiErrorResponse
                {
                    Detail = "Too many requests from this address. Try again in a minute.",
                },
                context.CancellationToken);
            return;
        }

        await next(context);
    }
}
