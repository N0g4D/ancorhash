using Ancorhash.Core.Abstractions;
using Ancorhash.Core.Exceptions;
using Ancorhash.Core.Merkle;
using Ancorhash.Core.Models;
using Microsoft.Extensions.Logging;

namespace Ancorhash.Core.Services;

/// <summary>
/// Orchestrazione della notarizzazione: validazione strict dei comandi (nessun
/// dato sporco raggiunge la blockchain) e delega al relayer. Un digest solo viene
/// ancorato così com'è. Di un run viene ancorata solo la radice dell'albero di
/// Merkle dei suoi digest, e ogni documento riceve la sua prova di inclusione.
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

    private const string DigestFormat =
        "deve essere un digest di 32 byte: 64 caratteri esadecimali (con o senza prefisso 0x) oppure Base64. Il digest zero non è ammesso.";

    public Task<NotarizationResult> NotarizeAsync(
        NotarizationCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var document = Parse(command.DocumentId, command.DocumentHash, fieldPrefix: string.Empty);
        ValidateChainId(command.ChainId);

        return AnchorAsync(command.ChainId, [document], cancellationToken);
    }

    public async Task<BatchNotarizationResult> NotarizeBatchAsync(
        BatchNotarizationCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.Items is not { Count: > 0 and <= MaxBatchSize })
        {
            throw new NotarizationValidationException(
                $"items deve contenere da 1 a {MaxBatchSize} documenti.");
        }

        var documents = command.Items
            .Select((item, index) => Parse(item?.DocumentId, item?.DocumentHash, $"items[{index}]."))
            .ToList();
        ValidateChainId(command.ChainId);

        // Le foglie sono i digest distinti in ordine crescente di byte: la radice
        // dipende solo dall'insieme dei documenti. Lo stesso run in un altro ordine,
        // o con dei duplicati, dà la stessa radice, che il relayer trova già ancorata.
        var leaves = documents.Select(document => document.Digest).Distinct().Order().ToArray();
        var tree = MerkleTree.Build(leaves.Select(leaf => leaf.ToArray()).ToArray());
        var root = Digest.FromBytes(tree.Root.Span);

        logger.LogInformation(
            "NotarizeBatch: avvio per {DocumentCount} documenti su chain {ChainId}: {LeafCount} digest distinti sotto la radice {Root}",
            documents.Count, command.ChainId, leaves.Length, root.ToString());

        // Sul registry va un solo digest, la radice: i digest dei documenti no.
        var outcome = await blockchainRelayer
            .AnchorAsync(command.ChainId, [root], cancellationToken)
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
            .Select(document => new BatchNotarizedDocument(
                document.DocumentId, document.Digest, proofs[document.Digest]))
            .ToList();

        logger.LogInformation(
            "NotarizeBatch: completata su chain {ChainId}: radice {Root} {Outcome}",
            outcome.ChainId,
            root.ToString(),
            anchoring.IsPending ? "in attesa di conferma"
                : anchoring.AlreadyAnchored ? "già ancorata"
                : "ancorata ora");

        return new BatchNotarizationResult(
            outcome.ChainId, outcome.RegistryAddress, outcome.AnchorerAddress, anchoring, tree.Size, notarized);
    }

    private async Task<NotarizationResult> AnchorAsync(
        int chainId,
        IReadOnlyList<(string DocumentId, Digest Digest)> documents,
        CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Notarize: avvio per {DocumentCount} documenti su chain {ChainId}",
            documents.Count, chainId);

        var outcome = await blockchainRelayer
            .AnchorAsync(chainId, documents.Select(document => document.Digest).ToArray(), cancellationToken)
            .ConfigureAwait(false);

        // Il relayer promette un esito per digest, nello stesso ordine: se così
        // non fosse, abbinare per posizione darebbe a un documento l'esito di un altro.
        if (outcome.Results.Count != documents.Count)
        {
            throw new InvalidOperationException(
                $"Il relayer ha restituito {outcome.Results.Count} esiti per {documents.Count} digest.");
        }

        var notarized = documents
            .Zip(outcome.Results, (document, anchoring) => new NotarizedDocument(document.DocumentId, anchoring))
            .ToList();

        logger.LogInformation(
            "Notarize: completata su chain {ChainId}: {AnchoredCount} ancorati ora, {ExistingCount} già ancorati, {PendingCount} in attesa di conferma",
            chainId,
            notarized.Count(document => document.Anchoring is { AlreadyAnchored: false, IsPending: false }),
            notarized.Count(document => document.Anchoring.AlreadyAnchored),
            notarized.Count(document => document.Anchoring.IsPending));

        return new NotarizationResult(
            outcome.ChainId, outcome.RegistryAddress, outcome.AnchorerAddress, notarized);
    }

    private static (string DocumentId, Digest Digest) Parse(
        string? documentId,
        string? documentHash,
        string fieldPrefix)
    {
        if (string.IsNullOrWhiteSpace(documentId))
        {
            throw new NotarizationValidationException($"{fieldPrefix}document_id è obbligatorio.");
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
                "chain_id è obbligatorio e deve essere un intero positivo (EIP-155).");
        }
    }
}
