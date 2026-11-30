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
/// POST /api/v1/notarize e POST /api/v1/notarize/batch — le API delle integrazioni
/// (bot, flussi RPA, agent): ancorano su AncorhashRegistry digest calcolati lato client.
/// Idempotenti: un digest già ancorato è un 200 con l'orario originale, mai un
/// errore. 202 se la transazione è partita ma la receipt non è arrivata in tempo:
/// ripetere la stessa richiesta è sicuro e restituisce l'orario di ancoraggio.
/// Autenticazione: header X-Api-Key, verificato da questo codice e non dall'host
/// (il trigger è anonimo) confrontandone lo SHA-256 con gli hash in Api:KeyHashes,
/// più un rate limit per chiave. Niente Turnstile: i client sono programmi. La demo
/// pubblica della web app è <see cref="DemoNotarizeFunction"/>.
/// </summary>
public sealed class NotarizeFunction(
    INotarizationService notarizationService,
    IApiKeyValidator apiKeyValidator,
    FixedWindowRateLimiter rateLimiter,
    IOptions<ApiKeyOptions> apiKeyOptions,
    IOptions<BlockchainOptions> blockchainOptions,
    ILogger<NotarizeFunction> logger)
{
    /// <summary>Header con la chiave API.</summary>
    public const string ApiKeyHeader = "X-Api-Key";

    private static readonly TimeSpan RateLimitWindow = TimeSpan.FromMinutes(1);

    [Function("Notarize")]
    public async Task<IActionResult> RunAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/notarize")]
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        var rejected = RejectUnauthorized(request, "Notarize");
        if (rejected is not null)
        {
            return rejected;
        }

        var (payload, invalidBody) = await ReadJsonAsync<NotarizeHttpRequest>(request, cancellationToken);
        if (payload is null)
        {
            return invalidBody!;
        }

        var command = new NotarizationCommand(
            DocumentId: payload.DocumentId ?? string.Empty,
            DocumentHash: payload.DocumentHash ?? string.Empty,
            ChainId: payload.ChainId ?? 0);

        return await RespondAsync(
            "Notarize",
            () => notarizationService.NotarizeAsync(command, cancellationToken),
            (result, explorerUrl) => NotarizeHttpResponse.From(result, result.Documents[0], explorerUrl),
            blockchainOptions.Value,
            logger);
    }

    [Function("NotarizeBatch")]
    public async Task<IActionResult> RunBatchAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/notarize/batch")]
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        var rejected = RejectUnauthorized(request, "NotarizeBatch");
        if (rejected is not null)
        {
            return rejected;
        }

        var (payload, invalidBody) = await ReadJsonAsync<NotarizeBatchHttpRequest>(request, cancellationToken);
        if (payload is null)
        {
            return invalidBody!;
        }

        var command = new BatchNotarizationCommand(
            Items: payload.Items?
                .Select(item => new NotarizationItem(
                    item?.DocumentId ?? string.Empty,
                    item?.DocumentHash ?? string.Empty))
                .ToList() ?? [],
            ChainId: payload.ChainId ?? 0);

        return await RespondAsync(
            "NotarizeBatch",
            () => notarizationService.NotarizeBatchAsync(command, cancellationToken),
            NotarizeBatchHttpResponse.From,
            blockchainOptions.Value,
            logger);
    }

    /// <summary>
    /// Prima di leggere il body: una chiave API valida (401), poi il rate limit di
    /// quella chiave (429). Le richieste senza chiave valida non consumano il limite
    /// di nessuna chiave. Della chiave, nei log, finisce solo l'identificativo
    /// ricavato dal suo hash, e solo quando è riconosciuta.
    /// </summary>
    private IActionResult? RejectUnauthorized(HttpRequest request, string operation)
    {
        var presented = request.Headers[ApiKeyHeader];

        // Una sola chiave per richiesta: più header X-Api-Key sono un errore del client.
        if (presented.Count != 1 || !apiKeyValidator.TryValidate(presented[0], out var keyId))
        {
            logger.LogWarning(
                "{Operation} rifiutata: chiave API {Reason} dall'IP {ClientIp}",
                operation,
                presented.Count == 0 ? "mancante" : "non valida",
                ClientIpResolver.Resolve(request.HttpContext));
            return Error(StatusCodes.Status401Unauthorized,
                $"Chiave API mancante o non valida: inviarla nell'header {ApiKeyHeader}.");
        }

        var limit = apiKeyOptions.Value.RequestsPerMinutePerKey;
        if (!rateLimiter.TryAcquire($"api-key:{keyId}", limit, RateLimitWindow, out var retryAfter))
        {
            logger.LogWarning(
                "{Operation} rifiutata: rate limit superato per la chiave API {ApiKeyId} ({MaxRequests} req/{WindowSeconds}s)",
                operation, keyId, limit, RateLimitWindow.TotalSeconds);
            request.HttpContext.Response.Headers.RetryAfter = FixedWindowRateLimiter.ToRetryAfterHeader(retryAfter);
            return Error(StatusCodes.Status429TooManyRequests,
                "Troppe richieste con questa chiave API. Riprovare dopo i secondi indicati da Retry-After.");
        }

        logger.LogInformation("{Operation}: richiesta con la chiave API {ApiKeyId}", operation, keyId);
        return null;
    }
}
