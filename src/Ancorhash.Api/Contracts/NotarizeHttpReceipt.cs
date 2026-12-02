using System.Text.Json.Serialization;
using Ancorhash.Core.Merkle;
using Ancorhash.Core.Models;

namespace Ancorhash.Api.Contracts;

/// <summary>
/// Ricevuta di un output, versione 1 del formato (docs/receipts.md): l'unico tipo di
/// ricevuta, per un output solo e per un output di un run. Ripete quello che serve a
/// verificarla da sola, salvata accanto al suo output: lo SHA-256 dell'output è
/// <see cref="Digest"/>, la prova porta dal digest a <see cref="Root"/>, e
/// anchoredAt(root, anchorer) sul registry restituisce <see cref="AnchoredAtUnix"/>.
/// È quello che controlla tools/verify_receipt.py, che definisce il formato.
/// </summary>
public sealed record NotarizeHttpReceipt
{
    /// <summary>Versione del formato della ricevuta.</summary>
    [JsonPropertyName("version")]
    public required int Version { get; init; }

    [JsonPropertyName("document_id")]
    public required string DocumentId { get; init; }

    /// <summary>Digest del documento in forma canonica: una foglia dell'albero, mai un record.</summary>
    [JsonPropertyName("digest")]
    public required string Digest { get; init; }

    /// <summary>Prova che il digest è una foglia dell'albero di cui <see cref="Root"/> è la radice.</summary>
    [JsonPropertyName("proof")]
    public required NotarizeHttpProof Proof { get; init; }

    /// <summary>Radice dell'albero: il valore ancorato sul registry.</summary>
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

    /// <summary>Transazione che ha ancorato la radice. Null se la radice era già ancorata.</summary>
    [JsonPropertyName("tx_hash")]
    public required string? TxHash { get; init; }

    /// <summary>Link alla transazione sul block explorer, se la rete ne ha uno e c'è una transazione.</summary>
    [JsonPropertyName("explorer_url")]
    public required string? ExplorerUrl { get; init; }

    /// <param name="result">Esito della notarizzazione: rete, registry, anchorer e radice.</param>
    /// <param name="document">Il documento della ricevuta, uno di quelli dell'esito.</param>
    /// <param name="explorerBaseUrl">URL base del block explorer della rete, se configurato.</param>
    public static NotarizeHttpReceipt From(
        NotarizationResult result,
        NotarizedDocument document,
        string? explorerBaseUrl)
    {
        var anchoring = result.Root;
        return new()
        {
            Version = ReceiptFormat.Version,
            DocumentId = document.DocumentId,
            Digest = document.Digest.ToString(),
            Proof = NotarizeHttpProof.From(document.Proof),
            Root = anchoring.Digest.ToString(),
            ChainId = result.ChainId,
            Registry = result.RegistryAddress,
            Anchorer = result.AnchorerAddress,
            AnchoredAt = ReceiptFormat.Timestamp(anchoring.AnchoredAt),
            AnchoredAtUnix = anchoring.AnchoredAt?.ToUnixTimeSeconds(),
            TxHash = anchoring.TransactionHash,
            ExplorerUrl = ReceiptFormat.TransactionUrl(explorerBaseUrl, anchoring.TransactionHash),
        };
    }
}

/// <summary>
/// Prova di inclusione di RFC 9162 dentro una ricevuta: si verifica con
/// l'algoritmo della sezione 2.1.3.2 e il solo SHA-256.
/// </summary>
public sealed record NotarizeHttpProof
{
    /// <summary>L'albero e la funzione di hash: "rfc9162-sha256".</summary>
    [JsonPropertyName("algorithm")]
    public required string Algorithm { get; init; }

    /// <summary>Posizione del digest tra le foglie, da zero: le foglie sono in ordine crescente di byte.</summary>
    [JsonPropertyName("leaf_index")]
    public required int LeafIndex { get; init; }

    /// <summary>Numero di foglie dell'albero.</summary>
    [JsonPropertyName("tree_size")]
    public required int TreeSize { get; init; }

    /// <summary>
    /// Gli hash dei fratelli dalla foglia verso la radice, esadecimali minuscoli con
    /// prefisso 0x. Vuoto se l'albero ha una sola foglia, come per un output solo:
    /// lì la radice è SHA-256(0x00 || digest).
    /// </summary>
    [JsonPropertyName("audit_path")]
    public required IReadOnlyList<string> AuditPath { get; init; }

    public static NotarizeHttpProof From(MerkleProof proof) => new()
    {
        Algorithm = MerkleTree.Algorithm,
        LeafIndex = proof.LeafIndex,
        TreeSize = proof.TreeSize,
        AuditPath = proof.AuditPath.Select(ReceiptFormat.Hex).ToList(),
    };
}
