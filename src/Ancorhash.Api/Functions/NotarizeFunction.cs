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
using static Ancorhash.Api.Http.NotarizationHttp;

namespace Ancorhash.Api.Functions;

/// <summary>
/// POST /api/v1/notarize e POST /api/v1/notarize/batch — le API delle integrazioni
/// (bot, flussi RPA, agent): ricevono digest calcolati lato client e ancorano su
/// AncorhashRegistry la radice dell'albero di Merkle di quei digest (RFC 9162,
/// SHA-256), mai un digest così com'è. /notarize/batch ancora un run di documenti
/// con un solo record e restituisce una ricevuta per documento con la prova di
/// inclusione. /notarize ancora un run di un solo documento: la radice è
/// SHA-256(0x00 || digest), e la risposta è la ricevuta di quel documento. Un digest
/// mandato a /notarize, alla demo o da solo a /notarize/batch è lo stesso record.
/// Idempotenti: un documento già ancorato, o un run con gli stessi digest, è un 200
/// con l'orario originale, mai un errore. 202 se la transazione è partita ma la
/// receipt non è arrivata in tempo: ripetere la stessa richiesta è sicuro e
/// restituisce l'orario di ancoraggio.
/// Limiti su ciò che entra: un body oltre 1 MB è un 413, anche senza Content-Length,
/// e un document_id oltre i 256 caratteri è un 400.
/// Autenticazione: header X-Api-Key e rate limit per chiave, con il controllo
/// comune agli endpoint delle integrazioni (<see cref="ApiKeyGate"/>): il trigger è
/// anonimo, la chiave la verifica il codice e non l'host. Niente Turnstile: i client
/// sono programmi. La demo pubblica della web app è <see cref="DemoNotarizeFunction"/>.
/// </summary>
public sealed class NotarizeFunction(
    INotarizationService notarizationService,
    ApiKeyGate apiKeyGate,
    IOptions<BlockchainOptions> blockchainOptions,
    ILogger<NotarizeFunction> logger)
{
    [Function("Notarize")]
    public Task<IActionResult> RunAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/notarize")]
        HttpRequest request,
        CancellationToken cancellationToken) =>
        GuardAsync("Notarize", logger, cancellationToken, () => NotarizeAsync(request, cancellationToken));

    [Function("NotarizeBatch")]
    public Task<IActionResult> RunBatchAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/notarize/batch")]
        HttpRequest request,
        CancellationToken cancellationToken) =>
        GuardAsync("NotarizeBatch", logger, cancellationToken, () => NotarizeBatchAsync(request, cancellationToken));

    private async Task<IActionResult> NotarizeAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var rejected = apiKeyGate.Reject(request, "Notarize");
        if (rejected is not null)
        {
            return rejected;
        }

        var (payload, invalidBody) = await ReadJsonAsync<NotarizeHttpRequest>(request, MaxBodyBytes, cancellationToken);
        if (payload is null)
        {
            return invalidBody!;
        }

        var command = new NotarizationCommand(
            DocumentId: payload.DocumentId ?? string.Empty,
            DocumentHash: payload.DocumentHash ?? string.Empty,
            ChainId: payload.ChainId ?? 0);

        var result = await notarizationService.NotarizeAsync(command, cancellationToken);
        return Respond(result, NotarizeHttpResponse.From, blockchainOptions.Value);
    }

    private async Task<IActionResult> NotarizeBatchAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var rejected = apiKeyGate.Reject(request, "NotarizeBatch");
        if (rejected is not null)
        {
            return rejected;
        }

        var (payload, invalidBody) = await ReadJsonAsync<NotarizeBatchHttpRequest>(
            request, MaxBodyBytes, cancellationToken);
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

        var result = await notarizationService.NotarizeBatchAsync(command, cancellationToken);
        return Respond(result, NotarizeBatchHttpResponse.From, blockchainOptions.Value);
    }
}
