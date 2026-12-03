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
/// del body JSON, mapping dell'esito sui codici HTTP e, intorno a tutto l'endpoint,
/// quello degli errori.
/// </summary>
internal static class NotarizationHttp
{
    /// <summary>
    /// Byte al massimo per il body di /notarize e /notarize/batch: 1 MB. Un run di
    /// 1.000 documenti con identificativi di 256 caratteri ASCII sta sotto i 400 KB;
    /// un carattere fuori da ASCII pesa di più, fino a sei byte se il client lo
    /// scrive come \uXXXX.
    /// </summary>
    public const int MaxBodyBytes = 1024 * 1024;

    /// <summary>
    /// Byte al massimo per il body della demo: 16 KB. Una sua richiesta è un digest,
    /// un chain id, un identificativo e il token di Turnstile, che per la
    /// documentazione di Cloudflare è di 2.048 caratteri al massimo.
    /// </summary>
    public const int MaxDemoBodyBytes = 16 * 1024;

    // I due 500 hanno un testo fisso: di quello che è successo dentro, al client non
    // arriva niente. Ripetere la richiesta è sicuro perché l'ancoraggio è idempotente.
    private const string TransactionFailed = "The transaction failed. Sending the same request again is safe.";
    private const string InternalError = "Internal error. Sending the same request again is safe.";

    /// <summary>
    /// Esegue un endpoint di notarizzazione e ne traduce le eccezioni in risposte: gli
    /// errori di dominio sui loro codici HTTP, e ogni altra eccezione, da qualunque
    /// punto dell'endpoint arrivi, in un 500 con un testo fisso. È qui che finisce,
    /// ad esempio, un Key Vault che rifiuta la firma. Il messaggio di un'eccezione va
    /// nel log, con l'eccezione, e mai nella risposta: può contenere indirizzi, nomi
    /// di risorse e risposte dei nodi.
    /// </summary>
    /// <param name="operation">Nome della Function, per i log.</param>
    /// <param name="logger">Il logger della Function.</param>
    /// <param name="cancellationToken">Il token della richiesta, quello che la Function riceve dall'host.</param>
    /// <param name="endpoint">L'endpoint, dalla lettura della richiesta alla risposta.</param>
    public static async Task<IActionResult> GuardAsync(
        string operation,
        ILogger logger,
        CancellationToken cancellationToken,
        Func<Task<IActionResult>> endpoint)
    {
        try
        {
            return await endpoint();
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
                "The blockchain node could not be reached. Try again later.");
        }
        catch (BlockchainTransactionException ex)
        {
            logger.LogError(ex, "{Operation}: ancoraggio on-chain fallito", operation);
            return Error(StatusCodes.Status500InternalServerError, TransactionFailed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Resta fuori solo la cancellazione della richiesta stessa: il client se n'è
            // andato e nessuno aspetta una risposta. Un'attesa interna scaduta, invece,
            // è un errore come gli altri.
            logger.LogError(ex, "{Operation}: errore inatteso", operation);
            return Error(StatusCodes.Status500InternalServerError, InternalError);
        }
    }

    /// <summary>
    /// Body JSON della richiesta, oppure la risposta che lo rifiuta: 413 se supera
    /// <paramref name="maxBytes"/>, 400 se non è il JSON atteso.
    /// </summary>
    /// <param name="request">La richiesta arrivata alla Function.</param>
    /// <param name="maxBytes">Byte al massimo per il body: <see cref="MaxBodyBytes"/> o <see cref="MaxDemoBodyBytes"/>.</param>
    /// <param name="cancellationToken">Il token della richiesta.</param>
    public static async Task<(T? Payload, IActionResult? Error)> ReadJsonAsync<T>(
        HttpRequest request,
        int maxBytes,
        CancellationToken cancellationToken)
        where T : class
    {
        // Una richiesta che dichiara la sua lunghezza riceve la risposta prima che se
        // ne legga un byte.
        if (request.ContentLength > maxBytes)
        {
            return (null, TooLarge(maxBytes));
        }

        if (!request.HasJsonContentType())
        {
            return (null, Error(StatusCodes.Status400BadRequest,
                "The body must be JSON (Content-Type: application/json)."));
        }

        // Senza Content-Length, come con Transfer-Encoding: chunked, la lunghezza si
        // scopre solo leggendo: il limite vale durante la lettura, che lì si ferma.
        var body = request.Body;
        request.Body = new SizeLimitedStream(body, maxBytes);
        try
        {
            var payload = await request.ReadFromJsonAsync<T>(cancellationToken);
            return payload is null
                ? (null, Error(StatusCodes.Status400BadRequest, "The request body is missing."))
                : (payload, null);
        }
        catch (JsonException)
        {
            return (null, Error(StatusCodes.Status400BadRequest, "Invalid JSON body."));
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, TooLarge(maxBytes));
        }
        finally
        {
            request.Body = body;
        }
    }

    /// <summary>
    /// La risposta di una notarizzazione riuscita: 200 se la radice è on-chain, 202 se
    /// la transazione attende ancora la conferma.
    /// </summary>
    /// <param name="result">Esito della notarizzazione.</param>
    /// <param name="toResponse">Il body della risposta, dall'esito e dall'URL base del block explorer della rete.</param>
    /// <param name="blockchainOptions">Le reti configurate, per l'URL del block explorer.</param>
    public static IActionResult Respond(
        NotarizationResult result,
        Func<NotarizationResult, string?, object> toResponse,
        BlockchainOptions blockchainOptions)
    {
        var body = toResponse(result, ExplorerUrl(blockchainOptions, result.ChainId));
        return result.IsPending
            ? new ObjectResult(body) { StatusCode = StatusCodes.Status202Accepted }
            : new OkObjectResult(body);
    }

    private static ObjectResult TooLarge(int maxBytes) =>
        Error(StatusCodes.Status413PayloadTooLarge,
            $"The request body is too large: the limit is {maxBytes} bytes.");

    private static string? ExplorerUrl(BlockchainOptions blockchainOptions, int chainId) =>
        blockchainOptions.Networks.TryGetValue(chainId, out var network)
            ? network.ExplorerUrl
            : null;
}
