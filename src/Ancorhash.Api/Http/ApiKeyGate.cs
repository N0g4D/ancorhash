using Ancorhash.Core.Abstractions;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Ancorhash.Api.Contracts.ApiResults;

namespace Ancorhash.Api.Http;

/// <summary>
/// Il controllo degli endpoint delle integrazioni (/notarize, /notarize/batch e
/// /chains), uno solo per tutti: una chiave API valida nell'header X-Api-Key, poi
/// il rate limit di quella chiave. La chiave la verifica questo codice e non l'host
/// (il trigger delle Function è anonimo), confrontandone lo SHA-256 con gli hash in
/// Api:KeyHashes. Il limite è per chiave e non per endpoint: le richieste di una
/// chiave si contano insieme, qualunque endpoint chiamino.
/// </summary>
public sealed class ApiKeyGate(
    IApiKeyValidator apiKeyValidator,
    FixedWindowRateLimiter rateLimiter,
    ClientIpResolver clientIpResolver,
    IOptions<ApiKeyOptions> apiKeyOptions,
    ILogger<ApiKeyGate> logger)
{
    /// <summary>Header con la chiave API.</summary>
    public const string HeaderName = "X-Api-Key";

    private static readonly TimeSpan RateLimitWindow = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Da chiamare prima di leggere il body e di ogni altro lavoro: una chiave API
    /// valida (401), poi il rate limit di quella chiave (429). Le richieste senza
    /// chiave valida non consumano il limite di nessuna chiave. Della chiave, nei
    /// log, finisce solo l'identificativo ricavato dal suo hash, e solo quando è
    /// riconosciuta.
    /// </summary>
    /// <param name="request">La richiesta arrivata alla Function.</param>
    /// <param name="operation">Nome della Function, per i log.</param>
    /// <returns>Null se la richiesta può proseguire, altrimenti la risposta con cui respingerla.</returns>
    public IActionResult? Reject(HttpRequest request, string operation)
    {
        var presented = request.Headers[HeaderName];

        // Una sola chiave per richiesta: più header X-Api-Key sono un errore del client.
        if (presented.Count != 1 || !apiKeyValidator.TryValidate(presented[0], out var keyId))
        {
            logger.LogWarning(
                "{Operation} rifiutata: chiave API {Reason} dall'IP {ClientIp}",
                operation,
                presented.Count == 0 ? "mancante" : "non valida",
                clientIpResolver.Resolve(request.HttpContext).ToString());
            return Error(StatusCodes.Status401Unauthorized,
                $"Chiave API mancante o non valida: inviarla nell'header {HeaderName}.");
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
