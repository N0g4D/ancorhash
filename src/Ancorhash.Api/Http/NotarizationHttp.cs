using System.Text.Json;
using Ancorhash.Core.Exceptions;
using Ancorhash.Core.Models;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using static Ancorhash.Api.Contracts.ApiResults;

namespace Ancorhash.Api.Http;

/// <summary>
/// Parti comuni agli endpoint di notarizzazione, la demo e le integrazioni: lettura
/// del body JSON e mapping dell'esito, e degli errori di dominio, sui codici HTTP.
/// </summary>
internal static class NotarizationHttp
{
    /// <summary>Body JSON della richiesta, oppure la risposta 400 che lo rifiuta.</summary>
    public static async Task<(T? Payload, IActionResult? Error)> ReadJsonAsync<T>(
        HttpRequest request,
        CancellationToken cancellationToken)
        where T : class
    {
        if (!request.HasJsonContentType())
        {
            return (null, Error(StatusCodes.Status400BadRequest,
                "Il body deve essere JSON (Content-Type: application/json)."));
        }

        try
        {
            var payload = await request.ReadFromJsonAsync<T>(cancellationToken);
            return payload is null
                ? (null, Error(StatusCodes.Status400BadRequest, "Body della richiesta mancante."))
                : (payload, null);
        }
        catch (JsonException)
        {
            return (null, Error(StatusCodes.Status400BadRequest, "Body JSON non valido."));
        }
    }

    /// <summary>
    /// Esegue la notarizzazione e mappa l'esito: 200 se tutto è on-chain, 202 se
    /// qualcosa attende la conferma, e gli errori di dominio sui codici HTTP.
    /// </summary>
    public static async Task<IActionResult> RespondAsync<TResult>(
        string operation,
        Func<Task<TResult>> notarize,
        Func<TResult, string?, object> toResponse,
        BlockchainOptions blockchainOptions,
        ILogger logger)
        where TResult : INotarizationResult
    {
        try
        {
            var result = await notarize();
            var body = toResponse(result, ExplorerUrl(blockchainOptions, result.ChainId));
            return result.IsPending
                ? new ObjectResult(body) { StatusCode = StatusCodes.Status202Accepted }
                : new OkObjectResult(body);
        }
        catch (NotarizationValidationException ex)
        {
            logger.LogWarning("{Operation} rifiutata: {Reason}", operation, ex.Message);
            return Error(StatusCodes.Status400BadRequest, ex.Message);
        }
        catch (UnsupportedChainException ex)
        {
            logger.LogWarning(
                "{Operation} rifiutata: chain {ChainId} non supportata", operation, ex.ChainId);
            return Error(StatusCodes.Status400BadRequest, ex.Message);
        }
        catch (BlockchainUnavailableException ex)
        {
            logger.LogError(ex, "{Operation}: nodo RPC non raggiungibile", operation);
            return Error(StatusCodes.Status502BadGateway,
                "Nodo blockchain non raggiungibile. Riprovare più tardi.");
        }
        catch (BlockchainTransactionException ex)
        {
            logger.LogError(ex, "{Operation}: ancoraggio on-chain fallito", operation);
            return Error(StatusCodes.Status500InternalServerError, ex.InnerException?.Message ?? ex.Message);
        }
    }

    private static string? ExplorerUrl(BlockchainOptions blockchainOptions, int chainId) =>
        blockchainOptions.Networks.TryGetValue(chainId, out var network)
            ? network.ExplorerUrl
            : null;
}
