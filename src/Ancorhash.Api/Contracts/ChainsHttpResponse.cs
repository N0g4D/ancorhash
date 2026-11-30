using System.Text.Json.Serialization;
using Ancorhash.Infrastructure.Configuration;

namespace Ancorhash.Api.Contracts;

/// <summary>Singola rete EVM esposta ai client.</summary>
public sealed record ChainInfo
{
    [JsonPropertyName("chain_id")]
    public required int ChainId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Costo stimato della notarizzazione in USD (0 per le testnet).</summary>
    [JsonPropertyName("estimated_cost_usd")]
    public required decimal EstimatedCostUsd { get; init; }

    /// <summary>True se la rete è una testnet: notarizzazione gratuita.</summary>
    [JsonPropertyName("is_free")]
    public required bool IsFree { get; init; }

    /// <summary>La rete configurata come la vede un client: senza nome è "Chain {id}".</summary>
    public static ChainInfo From(int chainId, NetworkConfig network, decimal estimatedCostUsd) => new()
    {
        ChainId = chainId,
        Name = network.Name ?? $"Chain {chainId}",
        EstimatedCostUsd = estimatedCostUsd,
        IsFree = network.IsTestnet,
    };
}

/// <summary>
/// Risposta 200 di GET /api/v1/chains e di GET /api/v1/demo/chains, che hanno la
/// stessa forma. Espone SOLO dati pubblici (chain_id, nome, stima costo): gli RPC
/// URL (con eventuali API key) e i segreti non escono mai dal backend.
/// </summary>
public sealed record ChainsHttpResponse
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "success";

    [JsonPropertyName("chains")]
    public required IReadOnlyList<ChainInfo> Chains { get; init; }

    /// <summary>Le reti in ordine di nome, e di chain id a parità di nome.</summary>
    public static ChainsHttpResponse From(IEnumerable<ChainInfo> chains) => new()
    {
        Chains =
        [
            .. chains
                .OrderBy(chain => chain.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(chain => chain.ChainId),
        ],
    };
}
