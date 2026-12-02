using System.Text.Json.Serialization;
using Ancorhash.Core.Models;

namespace Ancorhash.Api.Contracts;

/// <summary>
/// Risposta di POST /api/v1/notarize/batch. Di un run va sul registry un solo
/// record, la radice dell'albero di Merkle dei suoi digest: qui ci sono la radice,
/// l'esito del suo ancoraggio e una ricevuta per elemento richiesto, nello stesso
/// ordine. I singoli digest non sono ancorati.
/// </summary>
public sealed record NotarizeBatchHttpResponse
{
    /// <summary>
    /// "success" se la radice è on-chain (ancorata ora o già prima), "pending" se la
    /// transazione è partita ma la receipt non è arrivata in tempo.
    /// </summary>
    [JsonPropertyName("status")]
    public required string Status { get; init; }

    /// <summary>Radice dell'albero: il valore ancorato, esadecimale minuscolo con prefisso 0x.</summary>
    [JsonPropertyName("root")]
    public required string Root { get; init; }

    /// <summary>Numero di foglie dell'albero: i digest distinti della richiesta.</summary>
    [JsonPropertyName("tree_size")]
    public required int TreeSize { get; init; }

    [JsonPropertyName("chain_id")]
    public required int ChainId { get; init; }

    /// <summary>Indirizzo di AncorhashRegistry sulla rete.</summary>
    [JsonPropertyName("registry")]
    public required string Registry { get; init; }

    /// <summary>Indirizzo a cui è intestato il record della radice.</summary>
    [JsonPropertyName("anchorer")]
    public required string Anchorer { get; init; }

    /// <summary>Orario del primo ancoraggio della radice, ISO 8601 in UTC. Null finché la transazione è pending.</summary>
    [JsonPropertyName("anchored_at")]
    public required string? AnchoredAt { get; init; }

    /// <summary>Lo stesso orario in secondi Unix, come lo restituisce anchoredAt(root, anchorer) sul registry.</summary>
    [JsonPropertyName("anchored_at_unix")]
    public required long? AnchoredAtUnix { get; init; }

    /// <summary>Transazione dell'ancoraggio. Null se la radice era già ancorata.</summary>
    [JsonPropertyName("tx_hash")]
    public required string? TxHash { get; init; }

    /// <summary>True se lo stesso insieme di digest era già stato ancorato: nessuna transazione.</summary>
    [JsonPropertyName("already_anchored")]
    public required bool AlreadyAnchored { get; init; }

    /// <summary>Link alla transazione sul block explorer, se la rete ne ha uno e c'è una transazione.</summary>
    [JsonPropertyName("explorer_url")]
    public required string? ExplorerUrl { get; init; }

    /// <summary>Una ricevuta per elemento richiesto, nello stesso ordine.</summary>
    [JsonPropertyName("receipts")]
    public required IReadOnlyList<NotarizeHttpReceipt> Receipts { get; init; }

    /// <param name="result">Esito della notarizzazione del run.</param>
    /// <param name="explorerBaseUrl">URL base del block explorer della rete, se configurato.</param>
    public static NotarizeBatchHttpResponse From(NotarizationResult result, string? explorerBaseUrl)
    {
        var anchoring = result.Root;
        return new()
        {
            Status = anchoring.IsPending ? NotarizeHttpResponse.StatusPending : NotarizeHttpResponse.StatusSuccess,
            Root = anchoring.Digest.ToString(),
            TreeSize = result.TreeSize,
            ChainId = result.ChainId,
            Registry = result.RegistryAddress,
            Anchorer = result.AnchorerAddress,
            AnchoredAt = ReceiptFormat.Timestamp(anchoring.AnchoredAt),
            AnchoredAtUnix = anchoring.AnchoredAt?.ToUnixTimeSeconds(),
            TxHash = anchoring.TransactionHash,
            AlreadyAnchored = anchoring.AlreadyAnchored,
            ExplorerUrl = ReceiptFormat.TransactionUrl(explorerBaseUrl, anchoring.TransactionHash),
            Receipts = result.Documents
                .Select(document => NotarizeHttpReceipt.From(result, document, explorerBaseUrl))
                .ToList(),
        };
    }
}
