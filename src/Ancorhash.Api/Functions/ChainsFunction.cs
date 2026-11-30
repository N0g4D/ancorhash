using Ancorhash.Api.Contracts;
using Ancorhash.Api.Http;
using Ancorhash.Core.Abstractions;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ancorhash.Api.Functions;

/// <summary>
/// GET /api/v1/chains — le reti EVM configurate sul relayer, ognuna con la stima
/// del costo di un ancoraggio in USD. È un endpoint delle integrazioni, come
/// /api/v1/notarize: trigger anonimo, header X-Api-Key e rate limit per chiave, con
/// lo stesso controllo (<see cref="ApiKeyGate"/>). La stima delle reti che non sono
/// di test chiama un nodo e l'oracolo dei prezzi: per questo non è aperta a tutti.
/// La web app della demo legge le sue reti da <see cref="DemoChainsFunction"/>.
/// </summary>
public sealed class ChainsFunction(
    IOptions<BlockchainOptions> blockchainOptions,
    IBlockchainRelayer blockchainRelayer,
    ApiKeyGate apiKeyGate,
    ILogger<ChainsFunction> logger)
{
    [Function("Chains")]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "v1/chains")]
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        var rejected = apiKeyGate.Reject(request, "Chains");
        if (rejected is not null)
        {
            return rejected;
        }

        var networks = blockchainOptions.Value.Networks;

        // Stima costi in parallelo: le mainnet fanno chiamate RPC + oracolo,
        // le testnet ritornano 0 immediatamente.
        var chains = await Task.WhenAll(networks.Select(async entry =>
        {
            var (chainId, config) = (entry.Key, entry.Value);
            var estimatedCost = 0m;
            try
            {
                estimatedCost = await blockchainRelayer
                    .EstimateFiatCostAsync(chainId, cancellationToken);
            }
            catch (Exception ex)
            {
                // Una stima non disponibile non deve far fallire l'intero endpoint,
                // ma va segnalata a livello Error: un costo 0 su mainnet è un difetto,
                // non un dato di business.
                logger.LogError(ex,
                    "Stima costo non disponibile per chain {ChainId}, fallback a 0", chainId);
            }

            return ChainInfo.From(chainId, config, estimatedCost);
        }));

        return new OkObjectResult(ChainsHttpResponse.From(chains));
    }
}
