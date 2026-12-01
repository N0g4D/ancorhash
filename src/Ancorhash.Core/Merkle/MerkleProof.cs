namespace Ancorhash.Core.Merkle;

/// <summary>
/// Prova di inclusione di una foglia in un albero di Merkle di RFC 9162: con la
/// foglia e questi tre dati chiunque ricalcola la radice
/// (<see cref="MerkleTree.Verify"/>).
/// </summary>
/// <param name="LeafIndex">Posizione della foglia nell'albero, da zero.</param>
/// <param name="TreeSize">Numero di foglie dell'albero.</param>
/// <param name="AuditPath">
/// L'audit path della sezione 2.1.3.1: gli hash dei fratelli incontrati salendo
/// dalla foglia alla radice, ciascuno di <see cref="MerkleTree.HashLength"/> byte.
/// Vuoto se l'albero ha una sola foglia.
/// </param>
public sealed record MerkleProof(
    int LeafIndex,
    int TreeSize,
    IReadOnlyList<ReadOnlyMemory<byte>> AuditPath);
