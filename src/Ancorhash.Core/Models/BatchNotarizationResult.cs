using Ancorhash.Core.Merkle;

namespace Ancorhash.Core.Models;

/// <summary>
/// Esito della notarizzazione di un run. Sul registry c'è un solo record, la radice
/// dell'albero di Merkle dei digest del run, e ogni documento ha la prova che il
/// suo digest è una foglia di quell'albero: con il documento, la prova e
/// <c>anchoredAt(radice, anchorer)</c> chiunque lo verifica senza fidarsi di Ancorhash.
/// </summary>
/// <param name="ChainId">Chain ID EIP-155 della rete.</param>
/// <param name="RegistryAddress">Indirizzo di AncorhashRegistry su quella rete.</param>
/// <param name="AnchorerAddress">Indirizzo a cui è intestato il record della radice.</param>
/// <param name="Root">
/// Esito dell'ancoraggio della radice, che è il suo <see cref="AnchoringResult.Digest"/>.
/// </param>
/// <param name="TreeSize">Numero di foglie dell'albero: i digest distinti del run.</param>
/// <param name="Documents">Un documento per elemento richiesto, nello stesso ordine.</param>
public sealed record BatchNotarizationResult(
    int ChainId,
    string RegistryAddress,
    string AnchorerAddress,
    AnchoringResult Root,
    int TreeSize,
    IReadOnlyList<BatchNotarizedDocument> Documents) : INotarizationResult
{
    /// <summary>
    /// True se la transazione della radice attende ancora la conferma. Le prove sono
    /// già definitive: manca solo l'orario.
    /// </summary>
    public bool IsPending => Root.IsPending;
}

/// <summary>
/// Documento di un run: l'identificativo del chiamante, il suo digest e la prova
/// di inclusione del digest nell'albero. I documenti con lo stesso digest
/// condividono la foglia, e quindi la prova.
/// </summary>
/// <param name="DocumentId">Identificativo del documento per il chiamante.</param>
/// <param name="Digest">Digest del documento: la foglia dell'albero.</param>
/// <param name="Proof">Prova di inclusione della foglia sotto la radice del run.</param>
public sealed record BatchNotarizedDocument(
    string DocumentId,
    Digest Digest,
    MerkleProof Proof);
