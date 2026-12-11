using Ancorhash.Api.Contracts;
using Ancorhash.Api.Functions;
using Ancorhash.Api.Http;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ancorhash.Api.Middleware;

/// <summary>
/// Rate limiting per IP sulla demo pubblica, /api/v1/demo/notarize (finestra
/// fissa: max 5 richieste al minuto). Difesa anti-draining del relayer: il limite
/// scatta PRIMA che la function venga eseguita, quindi prima di qualsiasi
/// chiamata a Cloudflare o al nodo RPC. L'indirizzo è quello che dà
/// <see cref="ClientIpResolver"/>, dal fondo di X-Forwarded-For, e un IPv6 conta per
/// il suo /64 (<see cref="ClientAddress.Partition"/>). Il tetto della demo per tutta
/// la giornata, che vale per tutti gli indirizzi insieme, è nella sua function, dopo
/// Turnstile (<see cref="DemoNotarizeFunction"/>). Gli endpoint delle integrazioni
/// hanno invece un limite per chiave API, in <see cref="ApiKeyGate"/>;
/// /api/v1/demo/chains non ne ha, perché legge solo la configurazione.
/// </summary>
public sealed class RateLimitingMiddleware(
    FixedWindowRateLimiter rateLimiter,
    ClientIpResolver clientIpResolver,
    IOptions<DemoOptions> demoOptions,
    IOptions<ForwardedHeadersOptions> forwardedHeadersOptions,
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

        LogClientAddressDiagnostics(context, httpContext);

        var client = clientIpResolver.Resolve(httpContext);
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

    /// <summary>
    /// DIAGNOSTICA TEMPORANEA del branch diag/client-address, che non va unito a main:
    /// due righe per ogni richiesta a cui il limite si applica, con ciò che il worker e
    /// l'host sanno di chi chiama. Dei valori delle intestazioni decide
    /// <see cref="ClientAddressDiagnostics"/>. Non cambia la risposta e non fa fallire
    /// la richiesta: se una delle due righe non riesce, al suo posto ce n'è una che dice
    /// quale e con che tipo di eccezione.
    /// </summary>
    private void LogClientAddressDiagnostics(FunctionContext context, HttpContext httpContext)
    {
        try
        {
            logger.LogWarning(
                "DIAG client-address worker {Details}",
                ClientAddressDiagnostics.DescribeWorker(
                    httpContext,
                    clientIpResolver.Resolve(httpContext),
                    demoOptions.Value.TrustedProxyCount,
                    forwardedHeadersOptions.Value));
        }
        catch (Exception exception)
        {
            LogDiagnosticsFailure("worker", exception);
        }

        try
        {
            logger.LogWarning(
                "DIAG client-address host {Details}",
                ClientAddressDiagnostics.DescribeHost(context.BindingContext.BindingData));
        }
        catch (Exception exception)
        {
            LogDiagnosticsFailure("host", exception);
        }
    }

    private void LogDiagnosticsFailure(string line, Exception exception)
    {
        try
        {
            // Solo il tipo: il messaggio di un'eccezione può riportare ciò che ha letto.
            logger.LogWarning(
                "DIAG client-address failed {Line} {ExceptionType}", line, exception.GetType().FullName);
        }
        catch (Exception)
        {
            // Nemmeno un log che non riesce deve far fallire la richiesta.
        }
    }
}
