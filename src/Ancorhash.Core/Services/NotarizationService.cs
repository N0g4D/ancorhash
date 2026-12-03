using Ancorhash.Core.Abstractions;
using Ancorhash.Core.Exceptions;
using Ancorhash.Core.Merkle;
using Ancorhash.Core.Models;
using Microsoft.Extensions.Logging;

namespace Ancorhash.Core.Services;

/// <summary>
/// Orchestrazione della notarizzazione: validazione strict dei comandi (nessun
/// dato sporco raggiunge la blockchain) e delega al relayer. Ogni record è la
/// radice di un albero di Merkle di RFC 9162: quella dei digest di un run, oppure,
/// per un documento solo, quella dell'albero che ha il suo digest per unica foglia.
/// Ogni documento riceve la sua prova di inclusione.
/// <para>
/// Il digest di un client non va mai al relayer così com'è. Il registry non
/// distingue una radice dallo SHA-256 di un file: un file di 65 byte fatto di 0x01
/// e di due hash ha per SHA-256 l'hash di un nodo, e con quel digest come record chi
/// ha scritto il file mostrerebbe una ricevuta con una prova inventata per un
/// documento a sua scelta. Dietro il prefisso 0x00 di una foglia, lo SHA-256 di un
/// file non può passare per un nodo (decisione 4 di docs/tasks/02-merkle-roots.md).
/// </para>
/// </summary>
public sealed class NotarizationService(
    IBlockchainRelayer blockchainRelayer,
    ILogger<NotarizationService> logger) : INotarizationService
{
    /// <summary>
    /// Documenti al massimo per run. Il gas non dipende dal loro numero, perché sul
    /// registry va solo la radice: il limite tiene sotto controllo la risposta, che
    /// con 1.000 documenti ha audit path di 10 hash ed è di circa 1 MB.
    /// </summary>
    public const int MaxBatchSize = 1000;

    /// <summary>
    /// Caratteri al massimo per l'identificativo di un documento, contati come li
    /// conta <see cref="string.Length"/>. L'identificativo torna nella ricevuta così
    /// com'è: senza un limite, la dimensione di una ricevuta la deciderebbe chi chiama.
    /// </summary>
    public const int MaxDocumentIdLength = 256;

    // I messaggi di validazione sono in inglese: arrivano al client così come sono,
    // nel detail di un 400.
    private const string DigestFormat =
        "must be a 32-byte digest: 64 hex characters (with or without the 0x prefix) or Base64. The zero digest is not allowed.";

    public Task<NotarizationResult> NotarizeAsync(
        NotarizationCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var document = Parse(command.DocumentId, command.DocumentHash, fieldPrefix: string.Empty);
        ValidateChainId(command.ChainId);

        // Un run di un solo documento, per la stessa strada dei run.
        return AnchorRunAsync(command.ChainId, [document], cancellationToken);
    }

    public Task<NotarizationResult> NotarizeBatchAsync(
        BatchNotarizationCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.Items is not { Count: > 0 and <= MaxBatchSize })
        {
            throw new NotarizationValidationException(
                $"items must contain from 1 to {MaxBatchSize} documents.");
        }

        var documents = command.Items
            .Select((item, index) => Parse(item?.DocumentId, item?.DocumentHash, $"items[{index}]."))
            .ToList();
        ValidateChainId(command.ChainId);

        return AnchorRunAsync(command.ChainId, documents, cancellationToken);
    }

    /// <summary>
    /// Ancora un run, di uno o più documenti: costruisce l'albero dei loro digest e
    /// manda al relayer la sola radice. È l'unico punto da cui il servizio chiama il
    /// relayer, e gli passa sempre una radice.
    /// </summary>
    private async Task<NotarizationResult> AnchorRunAsync(
        int chainId,
        IReadOnlyList<(string DocumentId, Digest Digest)> documents,
        CancellationToken cancellationToken)
    {
        // Le foglie sono i digest distinti in ordine crescente di byte: la radice
        // dipende solo dall'insieme dei documenti. Lo stesso run in un altro ordine,
        // o con dei duplicati, dà la stessa radice, che il relayer trova già ancorata.
        // Con un digest solo la radice è il suo hash di foglia, SHA-256(0x00 || digest).
        var leaves = documents.Select(document => document.Digest).Distinct().Order().ToArray();
        var tree = MerkleTree.Build(leaves.Select(leaf => leaf.ToArray()).ToArray());
        var root = Digest.FromBytes(tree.Root.Span);

        logger.LogInformation(
            "Notarize: avvio per {DocumentCount} documenti su chain {ChainId}: {LeafCount} digest distinti sotto la radice {Root}",
            documents.Count, chainId, leaves.Length, root.ToString());

        // Sul registry va un solo valore, la radice: i digest dei documenti no.
        var outcome = await blockchainRelayer
            .AnchorAsync(chainId, [root], cancellationToken)
            .ConfigureAwait(false);

        // Il relayer promette l'esito del digest richiesto: con quello di un altro, le
        // ricevute darebbero per ancorata una radice che non lo è.
        if (outcome.Results is not [var anchoring] || anchoring.Digest != root)
        {
            throw new InvalidOperationException(
                $"Il relayer ha restituito {outcome.Results.Count} esiti, e non quello della radice {root}.");
        }

        var proofs = new Dictionary<Digest, MerkleProof>(leaves.Length);
        for (var leaf = 0; leaf < leaves.Length; leaf++)
        {
            proofs[leaves[leaf]] = tree.GetProof(leaf);
        }

        // Una ricevuta per documento, nell'ordine della richiesta: i documenti con
        // lo stesso digest condividono la foglia, e ognuno tiene il suo identificativo.
        var notarized = documents
            .Select(document => new NotarizedDocument(
                document.DocumentId, document.Digest, proofs[document.Digest]))
            .ToList();

        logger.LogInformation(
            "Notarize: completata su chain {ChainId}: radice {Root} {Outcome}",
            outcome.ChainId,
            root.ToString(),
            anchoring.IsPending ? "in attesa di conferma"
                : anchoring.AlreadyAnchored ? "già ancorata"
                : "ancorata ora");

        return new NotarizationResult(
            outcome.ChainId, outcome.RegistryAddress, outcome.AnchorerAddress, anchoring, tree.Size, notarized);
    }

    private static (string DocumentId, Digest Digest) Parse(
        string? documentId,
        string? documentHash,
        string fieldPrefix)
    {
        if (string.IsNullOrWhiteSpace(documentId))
        {
            throw new NotarizationValidationException($"{fieldPrefix}document_id is required.");
        }

        if (documentId.Length > MaxDocumentIdLength)
        {
            throw new NotarizationValidationException(
                $"{fieldPrefix}document_id must be at most {MaxDocumentIdLength} characters.");
        }

        if (!Digest.TryParse(documentHash, out var digest))
        {
            throw new NotarizationValidationException($"{fieldPrefix}document_hash {DigestFormat}");
        }

        return (documentId, digest);
    }

    private static void ValidateChainId(int chainId)
    {
        if (chainId <= 0)
        {
            throw new NotarizationValidationException(
                "chain_id is required and must be a positive integer (EIP-155).");
        }
    }
}
