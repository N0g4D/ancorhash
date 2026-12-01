using System.Text.Json.Serialization;
using Ancorhash.Core.Models;

namespace Ancorhash.Api.Contracts;

/// <summary>
/// Risposta di POST /api/v1/notarize e di POST /api/v1/demo/notarize: la ricevuta
/// dell'output (gli stessi campi di <see cref="NotarizeHttpReceipt"/>, nello stesso
/// ordine), più <see cref="Status"/> e <see cref="AlreadyAnchored"/>. Un output solo
/// è un run di uno: sul registry c'è <see cref="Root"/>, la radice dell'albero che
/// ha il digest per unica foglia, e non il digest. Con l'output e questa risposta
/// chiunque la verifica senza fidarsi di Ancorhash: la prova porta dal digest alla
/// radice, e anchoredAt(root, anchorer) sul registry restituisce l'orario.
/// </summary>
public sealed record NotarizeHttpResponse
{
    public const string StatusSuccess = "success";
    public const string StatusPending = "pending";

    /// <summary>
    /// "success" se il record è on-chain (ancorato ora o già prima), "pending" se
    /// la transazione è partita ma la receipt non è arrivata in tempo.
    /// </summary>
    [JsonPropertyName("status")]
    public required string Status { get; init; }

    /// <summary>Versione del formato della ricevuta.</summary>
    [JsonPropertyName("version")]
    public required int Version { get; init; }

    [JsonPropertyName("document_id")]
    public required string DocumentId { get; init; }

    /// <summary>Digest in forma canonica: esadecimale minuscolo con prefisso 0x. È la foglia dell'albero, non il record.</summary>
    [JsonPropertyName("digest")]
    public required string Digest { get; init; }

    /// <summary>Prova di un albero di una foglia: indice 0, dimensione 1 e audit path vuoto.</summary>
    [JsonPropertyName("proof")]
    public required NotarizeHttpProof Proof { get; init; }

    /// <summary>Radice dell'albero, SHA-256(0x00 || digest): il valore ancorato sul registry.</summary>
    [JsonPropertyName("root")]
    public required string Root { get; init; }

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

    /// <summary>True se lo stesso output era già stato ancorato: nessuna transazione.</summary>
    [JsonPropertyName("already_anchored")]
    public required bool AlreadyAnchored { get; init; }

    /// <summary>Link alla transazione sul block explorer, se la rete ne ha uno e c'è una transazione.</summary>
    [JsonPropertyName("explorer_url")]
    public required string? ExplorerUrl { get; init; }

    /// <param name="result">Esito della notarizzazione di un solo documento: un run di uno.</param>
    /// <param name="explorerBaseUrl">URL base del block explorer della rete, se configurato.</param>
    public static NotarizeHttpResponse From(NotarizationResult result, string? explorerBaseUrl)
    {
        var receipt = NotarizeHttpReceipt.From(result, result.Documents.Single(), explorerBaseUrl);
        return new()
        {
            Status = result.IsPending ? StatusPending : StatusSuccess,
            Version = receipt.Version,
            DocumentId = receipt.DocumentId,
            Digest = receipt.Digest,
            Proof = receipt.Proof,
            Root = receipt.Root,
            ChainId = receipt.ChainId,
            Registry = receipt.Registry,
            Anchorer = receipt.Anchorer,
            AnchoredAt = receipt.AnchoredAt,
            AnchoredAtUnix = receipt.AnchoredAtUnix,
            TxHash = receipt.TxHash,
            AlreadyAnchored = result.Root.AlreadyAnchored,
            ExplorerUrl = receipt.ExplorerUrl,
        };
    }
}
