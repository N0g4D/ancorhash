using Ancorhash.Core.Merkle;

namespace Ancorhash.Core.Models;

/// <summary>
/// Esito di una notarizzazione, di un solo documento o di un run. Sul registry c'è
/// sempre un solo record, la radice dell'albero di Merkle dei digest della
/// richiesta: per un documento solo, l'albero ha una foglia. Ogni documento ha la
/// prova che il suo digest è una foglia di quell'albero: con il documento, la prova
/// e <c>anchoredAt(radice, anchorer)</c> chiunque lo verifica senza fidarsi di
/// Ancorhash. Il digest di un documento non è mai un record.
/// </summary>
/// <param name="ChainId">Chain ID EIP-155 della rete.</param>
/// <param name="RegistryAddress">Indirizzo di AncorhashRegistry su quella rete.</param>
/// <param name="AnchorerAddress">Indirizzo a cui è intestato il record della radice.</param>
/// <param name="Root">
/// Esito dell'ancoraggio della radice, che è il suo <see cref="AnchoringResult.Digest"/>.
/// </param>
/// <param name="TreeSize">Numero di foglie dell'albero: i digest distinti della richiesta.</param>
/// <param name="Documents">Un documento per elemento richiesto, nello stesso ordine.</param>
public sealed record NotarizationResult(
    int ChainId,
    string RegistryAddress,
    string AnchorerAddress,
    AnchoringResult Root,
    int TreeSize,
    IReadOnlyList<NotarizedDocument> Documents)
{
    /// <summary>
    /// True se la transazione della radice attende ancora la conferma. Le prove sono
    /// già definitive: manca solo l'orario.
    /// </summary>
    public bool IsPending => Root.IsPending;
}

/// <summary>
/// Documento notarizzato: l'identificativo del chiamante, il suo digest e la prova
/// di inclusione del digest nell'albero. I documenti con lo stesso digest
/// condividono la foglia, e quindi la prova.
/// </summary>
/// <param name="DocumentId">Identificativo del documento per il chiamante.</param>
/// <param name="Digest">Digest del documento: una foglia dell'albero.</param>
/// <param name="Proof">Prova di inclusione della foglia sotto la radice.</param>
public sealed record NotarizedDocument(
    string DocumentId,
    Digest Digest,
    MerkleProof Proof);
