using Ancorhash.Api.Contracts;
using Ancorhash.Api.Http;
using Ancorhash.Core.Abstractions;
using Ancorhash.Core.Models;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Ancorhash.Api.Contracts.ApiResults;
using static Ancorhash.Api.Http.NotarizationHttp;

namespace Ancorhash.Api.Functions;

/// <summary>
/// POST /api/v1/demo/notarize — la demo pubblica della web app: un output per
/// richiesta, e solo su reti di test (IsTestnet = true), dove il gas non vale niente.
/// Come /api/v1/notarize ancora un run di uno, la radice SHA-256(0x00 || digest), e
/// non il digest così com'è.
/// Anonima e senza chiave API, perché una chiave nel bundle del browser sarebbe
/// pubblica: la proteggono il rate limit per IP del <see cref="Middleware.RateLimitingMiddleware"/>,
/// Cloudflare Turnstile, verificato prima di ogni validazione di dominio, e un tetto
/// di richieste per tutta la giornata (Demo:MaxRequestsPerDay), che ferma anche
/// molti indirizzi insieme. Un body oltre i 16 KB è un 413, anche senza
/// Content-Length. Stessa idempotenza e stessa ricevuta di /api/v1/notarize, che è
/// l'endpoint per le integrazioni (<see cref="NotarizeFunction"/>).
/// </summary>
public sealed class DemoNotarizeFunction(
    INotarizationService notarizationService,
    ITurnstileValidator turnstileValidator,
    ClientIpResolver clientIpResolver,
    FixedWindowRateLimiter rateLimiter,
    IOptions<BlockchainOptions> blockchainOptions,
    IOptions<DemoOptions> demoOptions,
    ILogger<DemoNotarizeFunction> logger)
{
    /// <summary>
    /// Percorso dell'endpoint, con il prefisso "api" predefinito di host.json: è
    /// quello su cui il <see cref="Middleware.RateLimitingMiddleware"/> applica il limite per IP.
    /// </summary>
    public const string EndpointPath = "/api/v1/demo/notarize";

    // Il tetto giornaliero ha un solo contatore, per tutti i client insieme, in una
    // finestra di 24 ore che parte dalla prima richiesta contata.
    private const string DailyCeilingPartition = "demo-day";
    private static readonly TimeSpan DailyCeilingWindow = TimeSpan.FromHours(24);

    [Function("DemoNotarize")]
    public Task<IActionResult> RunAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/demo/notarize")]
        HttpRequest request,
        CancellationToken cancellationToken) =>
        GuardAsync("DemoNotarize", logger, cancellationToken, () => NotarizeAsync(request, cancellationToken));

    private async Task<IActionResult> NotarizeAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var (payload, invalidBody) = await ReadJsonAsync<DemoNotarizeHttpRequest>(
            request, MaxDemoBodyBytes, cancellationToken);
        if (payload is null)
        {
            return invalidBody!;
        }

        var rejected = await RejectUnverifiedAsync(request, payload.TurnstileToken, cancellationToken)
            ?? RejectOverTheDailyCeiling(request);
        if (rejected is not null)
        {
            return rejected;
        }

        var chainId = payload.ChainId ?? 0;
        if (blockchainOptions.Value.Networks.TryGetValue(chainId, out var network) && !network.IsTestnet)
        {
            logger.LogWarning(
                "DemoNotarize rifiutata: la chain {ChainId} non è una rete di test", chainId);
            return Error(StatusCodes.Status400BadRequest,
                $"The demo works on test networks only, and the network with chain_id {chainId} is not one. For other networks use /api/v1/notarize, with an API key.");
        }

        var command = new NotarizationCommand(
            DocumentId: payload.DocumentId ?? string.Empty,
            DocumentHash: payload.DocumentHash ?? string.Empty,
            ChainId: chainId);

        var result = await notarizationService.NotarizeAsync(command, cancellationToken);
        return Respond(result, NotarizeHttpResponse.From, blockchainOptions.Value);
    }

    /// <summary>
    /// Difesa anti-draining: la verifica anti-bot avviene PRIMA di ogni
    /// validazione di dominio e di ogni interazione con la blockchain. A Turnstile
    /// va l'indirizzo completo del client, se si conosce.
    /// </summary>
    private async Task<IActionResult?> RejectUnverifiedAsync(
        HttpRequest request,
        string? turnstileToken,
        CancellationToken cancellationToken)
    {
        var client = clientIpResolver.Resolve(request.HttpContext);
        if (await turnstileValidator.ValidateAsync(turnstileToken ?? string.Empty, client.Address, cancellationToken))
        {
            return null;
        }

        logger.LogWarning(
            "DemoNotarize bloccata: verifica Turnstile fallita per IP {ClientIp}", client.ToString());
        return Error(StatusCodes.Status403Forbidden,
            "The anti-bot check failed. Reload the page and try again.");
    }

    /// <summary>
    /// Il tetto della demo per tutta la giornata (Demo:MaxRequestsPerDay): conta ogni
    /// richiesta che ha superato Turnstile, da qualunque indirizzo arrivi e qualunque
    /// esito abbia poi. Viene dopo Turnstile, così chi non lo supera non consuma il
    /// tetto di tutti, e prima di ogni validazione di dominio e di ogni interazione
    /// con la blockchain.
    /// </summary>
    private IActionResult? RejectOverTheDailyCeiling(HttpRequest request)
    {
        var ceiling = demoOptions.Value.MaxRequestsPerDay;
        if (rateLimiter.TryAcquire(DailyCeilingPartition, ceiling, DailyCeilingWindow, out var retryAfter))
        {
            return null;
        }

        logger.LogWarning(
            "DemoNotarize rifiutata: tetto giornaliero della demo raggiunto ({MaxRequests} richieste in {WindowHours} ore)",
            ceiling, DailyCeilingWindow.TotalHours);
        request.HttpContext.Response.Headers.RetryAfter = FixedWindowRateLimiter.ToRetryAfterHeader(retryAfter);
        return Error(StatusCodes.Status429TooManyRequests,
            "The demo has reached its daily limit. Try again later.");
    }
}
