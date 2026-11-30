using Ancorhash.Api.Contracts;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;

namespace Ancorhash.Api.Functions;

/// <summary>
/// GET /api/v1/demo/chains — le reti su cui la demo pubblica può ancorare: solo
/// quelle di test (IsTestnet = true), con la stessa forma di risposta di
/// /api/v1/chains, costo 0 e is_free true. Anonima come
/// <see cref="DemoNotarizeFunction"/>, perché la chiama la web app, ma senza
/// Turnstile e senza limite per IP: legge solo la configurazione, e questa classe
/// non riceve né il relayer né altro con cui chiamare un nodo. Le reti con le stime
/// di costo sono in <see cref="ChainsFunction"/>, dietro la chiave API.
/// </summary>
public sealed class DemoChainsFunction(IOptions<BlockchainOptions> blockchainOptions)
{
    [Function("DemoChains")]
    public IActionResult Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/demo/chains")]
        HttpRequest request)
    {
        var testNetworks = blockchainOptions.Value.Networks
            .Where(entry => entry.Value.IsTestnet)
            .Select(entry => ChainInfo.From(entry.Key, entry.Value, estimatedCostUsd: 0m));

        return new OkObjectResult(ChainsHttpResponse.From(testNetworks));
    }
}
