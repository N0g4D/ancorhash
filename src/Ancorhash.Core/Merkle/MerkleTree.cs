using System.Numerics;
using System.Security.Cryptography;

namespace Ancorhash.Core.Merkle;

/// <summary>
/// Albero di Merkle di RFC 9162, sezione 2.1: il Merkle Tree Hash di Certificate
/// Transparency, con SHA-256.
/// <list type="bullet">
/// <item>Hash di una foglia: <c>SHA-256(0x00 || foglia)</c>.</item>
/// <item>Hash di un nodo: <c>SHA-256(0x01 || sinistro || destro)</c>.</item>
/// <item>Con n &gt; 1 foglie, k è la più grande potenza di due minore di n, e
/// l'hash dell'albero è l'hash del nodo che ha a sinistra l'albero delle prime k
/// foglie e a destra quello delle altre.</item>
/// </list>
/// I due prefissi impediscono a un nodo interno di passare per una foglia. Serve
/// solo SHA-256: chiunque rifà i conti in qualunque linguaggio, senza librerie
/// Ethereum. Le foglie possono avere qualunque lunghezza, e l'ordine è quello in
/// cui arrivano: sceglierlo spetta a chi costruisce l'albero.
/// </summary>
public sealed class MerkleTree
{
    /// <summary>Nome di questo albero nelle ricevute, nel campo <c>proof.algorithm</c>.</summary>
    public const string Algorithm = "rfc9162-sha256";

    /// <summary>Lunghezza in byte di ogni hash dell'albero: la radice e gli elementi degli audit path.</summary>
    public const int HashLength = 32;

    private const byte LeafPrefix = 0x00;
    private const byte NodePrefix = 0x01;

    private readonly byte[] _root;
    private readonly MerkleProof[] _proofs;

    private MerkleTree(byte[] root, MerkleProof[] proofs)
    {
        _root = root;
        _proofs = proofs;
    }

    /// <summary>Numero di foglie: il <c>tree_size</c> delle prove.</summary>
    public int Size => _proofs.Length;

    /// <summary>Radice dell'albero, di <see cref="HashLength"/> byte.</summary>
    public ReadOnlyMemory<byte> Root => _root;

    /// <summary>
    /// Costruisce l'albero delle foglie, nell'ordine dato, con la prova di inclusione
    /// di ognuna. Le foglie vengono lette qui e non servono più dopo.
    /// </summary>
    /// <exception cref="ArgumentException">Nessuna foglia: una radice sta sempre per almeno una foglia.</exception>
    public static MerkleTree Build(IReadOnlyList<byte[]> leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        if (leaves.Count == 0)
        {
            throw new ArgumentException("Un albero di Merkle ha almeno una foglia.", nameof(leaves));
        }

        var leafHashes = new byte[leaves.Count][];
        var paths = new List<ReadOnlyMemory<byte>>[leaves.Count];
        for (var leaf = 0; leaf < leaves.Count; leaf++)
        {
            ArgumentNullException.ThrowIfNull(leaves[leaf], nameof(leaves));
            leafHashes[leaf] = HashLeaf(leaves[leaf]);
            paths[leaf] = [];
        }

        var root = HashSubtree(leafHashes, paths, start: 0, count: leafHashes.Length);
        var proofs = new MerkleProof[paths.Length];
        for (var leaf = 0; leaf < paths.Length; leaf++)
        {
            proofs[leaf] = new MerkleProof(leaf, paths.Length, paths[leaf].AsReadOnly());
        }

        return new MerkleTree(root, proofs);
    }

    /// <summary>Prova di inclusione della foglia in posizione <paramref name="leafIndex"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Indice fuori dall'albero.</exception>
    public MerkleProof GetProof(int leafIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(leafIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(leafIndex, Size);
        return _proofs[leafIndex];
    }

    /// <summary>
    /// Verifica una prova di inclusione con l'algoritmo di RFC 9162, sezione
    /// 2.1.3.2: ricalcola la radice dalla foglia e dall'audit path, e la confronta
    /// con <paramref name="root"/>. È lo stesso conto di tools/verify_receipt.py.
    /// </summary>
    /// <remarks>
    /// La dimensione dell'albero entra nel conto solo per la forma del percorso, cioè
    /// da che lato sta ogni fratello e quanti sono: una prova resta valida con
    /// un'altra dimensione che dia alla foglia un percorso della stessa forma.
    /// </remarks>
    /// <param name="leaf">La foglia così com'era quando l'albero è stato costruito, non il suo hash.</param>
    /// <param name="proof">La prova da verificare.</param>
    /// <param name="root">La radice attesa.</param>
    public static bool Verify(ReadOnlySpan<byte> leaf, MerkleProof proof, ReadOnlySpan<byte> root)
    {
        ArgumentNullException.ThrowIfNull(proof);
        if (proof.LeafIndex < 0 || proof.LeafIndex >= proof.TreeSize)
        {
            return false;
        }

        // fn e sn di RFC 9162: la posizione della foglia e quella dell'ultima foglia,
        // che salgono di un livello a ogni elemento del percorso.
        var (node, last) = (proof.LeafIndex, proof.TreeSize - 1);
        var hash = HashLeaf(leaf);
        foreach (var sibling in proof.AuditPath)
        {
            // last a zero vuol dire radice già raggiunta: il percorso è troppo lungo.
            if (last == 0 || sibling.Length != HashLength)
            {
                return false;
            }

            if ((node & 1) == 1 || node == last)
            {
                // Il fratello sta a sinistra. Un nodo senza fratello a destra sale
                // senza hash finché non ne trova uno a sinistra.
                hash = HashNode(sibling.Span, hash);
                while ((node & 1) == 0 && node != 0)
                {
                    node >>= 1;
                    last >>= 1;
                }
            }
            else
            {
                hash = HashNode(hash, sibling.Span);
            }

            node >>= 1;
            last >>= 1;
        }

        // last diverso da zero vuol dire radice non raggiunta: il percorso è troppo corto.
        return last == 0 && root.SequenceEqual(hash);
    }

    /// <summary>
    /// Hash dell'albero delle foglie da <paramref name="start"/>, in numero di
    /// <paramref name="count"/> (RFC 9162, 2.1.1). Salendo completa gli audit path
    /// (2.1.3.1): ogni foglia di una metà riceve l'hash dell'altra metà, dopo gli
    /// elementi dei livelli più bassi.
    /// </summary>
    private static byte[] HashSubtree(
        byte[][] leafHashes,
        List<ReadOnlyMemory<byte>>[] paths,
        int start,
        int count)
    {
        if (count == 1)
        {
            return leafHashes[start];
        }

        // La più grande potenza di due minore di count.
        var split = 1 << BitOperations.Log2((uint)(count - 1));
        var left = HashSubtree(leafHashes, paths, start, split);
        var right = HashSubtree(leafHashes, paths, start + split, count - split);

        for (var leaf = start; leaf < start + split; leaf++)
        {
            paths[leaf].Add(right);
        }

        for (var leaf = start + split; leaf < start + count; leaf++)
        {
            paths[leaf].Add(left);
        }

        return HashNode(left, right);
    }

    private static byte[] HashLeaf(ReadOnlySpan<byte> leaf)
    {
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha256.AppendData([LeafPrefix]);
        sha256.AppendData(leaf);
        return sha256.GetHashAndReset();
    }

    private static byte[] HashNode(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        Span<byte> node = stackalloc byte[1 + (2 * HashLength)];
        node[0] = NodePrefix;
        left.CopyTo(node[1..]);
        right.CopyTo(node[(1 + HashLength)..]);
        return SHA256.HashData(node);
    }
}
