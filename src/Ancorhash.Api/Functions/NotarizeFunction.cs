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
/// (bot, flussi RPA, agent): ancorano su AncorhashRegistry digest calcolati lato client.
/// /notarize ancora il digest stesso. /notarize/batch ancora un run di documenti con
/// un solo record, la radice dell'albero di Merkle dei loro digest, e restituisce
/// una ricevuta per documento con la prova di inclusione: i singoli digest non
/// vanno sul registry.
/// Idempotenti: un digest già ancorato, o un run con gli stessi digest, è un 200 con
/// l'orario originale, mai un errore. 202 se la transazione è partita ma la receipt
/// non è arrivata in tempo: ripetere la stessa richiesta è sicuro e restituisce
/// l'orario di ancoraggio.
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
    public async Task<IActionResult> RunAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "v1/notarize")]
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        var rejected = apiKeyGate.Reject(request, "Notarize");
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
        var rejected = apiKeyGate.Reject(request, "NotarizeBatch");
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
}
