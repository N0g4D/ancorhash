using System.Text.Json.Serialization;
using Ancorhash.Core.Merkle;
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

    /// <summary>Radice dell'albero: il digest ancorato, esadecimale minuscolo con prefisso 0x.</summary>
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
    public required IReadOnlyList<NotarizeBatchHttpReceipt> Receipts { get; init; }

    /// <param name="result">Esito della notarizzazione del run.</param>
    /// <param name="explorerBaseUrl">URL base del block explorer della rete, se configurato.</param>
    public static NotarizeBatchHttpResponse From(BatchNotarizationResult result, string? explorerBaseUrl)
    {
        var anchoring = result.Root;
        var root = anchoring.Digest.ToString();
        var anchoredAt = ReceiptFormat.Timestamp(anchoring.AnchoredAt);
        var anchoredAtUnix = anchoring.AnchoredAt?.ToUnixTimeSeconds();
        var explorerUrl = ReceiptFormat.TransactionUrl(explorerBaseUrl, anchoring.TransactionHash);

        return new()
        {
            Status = anchoring.IsPending ? NotarizeHttpResponse.StatusPending : NotarizeHttpResponse.StatusSuccess,
            Root = root,
            TreeSize = result.TreeSize,
            ChainId = result.ChainId,
            Registry = result.RegistryAddress,
            Anchorer = result.AnchorerAddress,
            AnchoredAt = anchoredAt,
            AnchoredAtUnix = anchoredAtUnix,
            TxHash = anchoring.TransactionHash,
            AlreadyAnchored = anchoring.AlreadyAnchored,
            ExplorerUrl = explorerUrl,
            Receipts = result.Documents
                .Select(document => new NotarizeBatchHttpReceipt
                {
                    Version = ReceiptFormat.Version,
                    DocumentId = document.DocumentId,
                    Digest = document.Digest.ToString(),
                    Proof = NotarizeBatchHttpProof.From(document.Proof),
                    Root = root,
                    ChainId = result.ChainId,
                    Registry = result.RegistryAddress,
                    Anchorer = result.AnchorerAddress,
                    AnchoredAt = anchoredAt,
                    AnchoredAtUnix = anchoredAtUnix,
                    TxHash = anchoring.TransactionHash,
                    ExplorerUrl = explorerUrl,
                })
                .ToList(),
        };
    }
}

/// <summary>
/// Ricevuta di un documento di un run, versione 1 del formato (docs/receipts.md).
/// Ripete quello che serve a verificarla da sola, salvata accanto al suo output:
/// lo SHA-256 dell'output è <see cref="Digest"/>, la prova porta dal digest a
/// <see cref="Root"/>, e anchoredAt(root, anchorer) sul registry restituisce
/// <see cref="AnchoredAtUnix"/>. È quello che controlla tools/verify_receipt.py.
/// </summary>
public sealed record NotarizeBatchHttpReceipt
{
    /// <summary>Versione del formato della ricevuta.</summary>
    [JsonPropertyName("version")]
    public required int Version { get; init; }

    [JsonPropertyName("document_id")]
    public required string DocumentId { get; init; }

    /// <summary>Digest del documento in forma canonica: una foglia dell'albero, non ancorata da sola.</summary>
    [JsonPropertyName("digest")]
    public required string Digest { get; init; }

    /// <summary>Prova che il digest è una foglia dell'albero di cui <see cref="Root"/> è la radice.</summary>
    [JsonPropertyName("proof")]
    public required NotarizeBatchHttpProof Proof { get; init; }

    /// <summary>Radice dell'albero del run: il digest ancorato sul registry.</summary>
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
}

/// <summary>
/// Prova di inclusione di RFC 9162 dentro una ricevuta: si verifica con
/// l'algoritmo della sezione 2.1.3.2 e il solo SHA-256.
/// </summary>
public sealed record NotarizeBatchHttpProof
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
    /// prefisso 0x. Vuoto se l'albero ha una sola foglia.
    /// </summary>
    [JsonPropertyName("audit_path")]
    public required IReadOnlyList<string> AuditPath { get; init; }

    public static NotarizeBatchHttpProof From(MerkleProof proof) => new()
    {
        Algorithm = MerkleTree.Algorithm,
        LeafIndex = proof.LeafIndex,
        TreeSize = proof.TreeSize,
        AuditPath = proof.AuditPath.Select(ReceiptFormat.Hex).ToList(),
    };
}
