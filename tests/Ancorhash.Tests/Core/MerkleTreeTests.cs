using System.Security.Cryptography;
using Ancorhash.Core.Merkle;

namespace Ancorhash.Tests.Core;

/// <summary>
/// L'albero di Merkle di RFC 9162, sezione 2.1, sulle foglie di test
/// dell'implementazione di riferimento di Certificate Transparency: l'appendice A
/// di docs/tasks/02-merkle-roots.md. Le foglie non sono lunghe 32 byte, e la prima
/// è vuota.
/// </summary>
public sealed class MerkleTreeTests
{
    private static readonly byte[][] RfcLeaves =
        new[] { "", "00", "10", "2021", "3031", "40414243", "5051525354555657", "606162636465666768696a6b6c6d6e6f" }
            .Select(Convert.FromHexString)
            .ToArray();

    /// <summary>Ogni foglia di ogni albero delle prime n foglie, con n da 1 a 8.</summary>
    public static TheoryData<int, int> EveryLeafOfEveryRfcTree()
    {
        var leaves = new TheoryData<int, int>();
        for (var treeSize = 1; treeSize <= RfcLeaves.Length; treeSize++)
        {
            for (var leafIndex = 0; leafIndex < treeSize; leafIndex++)
            {
                leaves.Add(treeSize, leafIndex);
            }
        }

        return leaves;
    }

    [Theory]
    [InlineData(1, "6e340b9cffb37a989ca544e6bb780a2c78901d3fb33738768511a30617afa01d")]
    [InlineData(2, "fac54203e7cc696cf0dfcb42c92a1d9dbaf70ad9e621f4bd8d98662f00e3c125")]
    [InlineData(3, "aeb6bcfe274b70a14fb067a5e5578264db0fa9b51af5e0ba159158f329e06e77")]
    [InlineData(4, "d37ee418976dd95753c1c73862b9398fa2a2cf9b4ff0fdfe8b30cd95209614b7")]
    [InlineData(5, "4e3bbb1f7b478dcfe71fb631631519a3bca12c9aefca1612bfce4c13a86264d4")]
    [InlineData(6, "76e67dadbcdf1e10e1b74ddc608abd2f98dfb16fbce75277b5232a127f2087ef")]
    [InlineData(7, "ddb89be403809e325750d3d263cd78929c2942b7942a34b77e122c9594a74c8c")]
    [InlineData(8, "5dc9da79a70659a9ad559cb701ded9a2ab9d823aad2f4960cfe370eff4604328")]
    public void Root_OfTheFirstRfcTestLeaves_IsTheOneOfTheReferenceImplementation(int treeSize, string expectedRoot)
    {
        var tree = MerkleTree.Build(RfcLeaves[..treeSize]);

        Assert.Equal(treeSize, tree.Size);
        Assert.Equal(expectedRoot, Convert.ToHexStringLower(tree.Root.Span));
    }

    [Theory]
    [MemberData(nameof(EveryLeafOfEveryRfcTree))]
    public void InclusionProof_OfEveryLeaf_Verifies(int treeSize, int leafIndex)
    {
        var (tree, proof) = Prove(treeSize, leafIndex);

        Assert.Equal(leafIndex, proof.LeafIndex);
        Assert.Equal(treeSize, proof.TreeSize);
        Assert.Equal(PathShape(leafIndex, treeSize).Length, proof.AuditPath.Count);
        Assert.True(MerkleTree.Verify(RfcLeaves[leafIndex], proof, tree.Root.Span));
    }

    [Theory]
    [MemberData(nameof(EveryLeafOfEveryRfcTree))]
    public void InclusionProof_FailsWithOneByteOfTheAuditPathChanged(int treeSize, int leafIndex)
    {
        var (tree, proof) = Prove(treeSize, leafIndex);

        for (var element = 0; element < proof.AuditPath.Count; element++)
        {
            for (var position = 0; position < MerkleTree.HashLength; position++)
            {
                var changed = proof.AuditPath[element].ToArray();
                changed[position] ^= 0x01;
                var tampered = proof with { AuditPath = Replace(proof.AuditPath, element, changed) };

                Assert.False(
                    MerkleTree.Verify(RfcLeaves[leafIndex], tampered, tree.Root.Span),
                    $"elemento {element}, byte {position}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(EveryLeafOfEveryRfcTree))]
    public void InclusionProof_FailsWithAWrongLeafIndex(int treeSize, int leafIndex)
    {
        var (tree, proof) = Prove(treeSize, leafIndex);

        // Ogni altra foglia dell'albero, e i due indici appena fuori.
        for (var wrong = -1; wrong <= treeSize; wrong++)
        {
            if (wrong != leafIndex)
            {
                Assert.False(
                    MerkleTree.Verify(RfcLeaves[leafIndex], proof with { LeafIndex = wrong }, tree.Root.Span),
                    $"leaf_index {wrong}");
            }
        }
    }

    /// <summary>
    /// La verifica di RFC 9162 lega la prova alla dimensione dell'albero solo
    /// attraverso la forma del percorso: da che lato sta ogni fratello, e quanti
    /// sono. La foglia 0 di un albero da 8 ha lo stesso percorso in un albero da 5,
    /// 6 o 7 foglie, e con quelle dimensioni la stessa prova porta alla stessa
    /// radice. Con ogni altra dimensione sbagliata la verifica deve fallire.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryLeafOfEveryRfcTree))]
    public void InclusionProof_FailsWithAWrongTreeSize_WheneverItChangesTheShapeOfThePath(int treeSize, int leafIndex)
    {
        var (tree, proof) = Prove(treeSize, leafIndex);
        var shape = PathShape(leafIndex, treeSize);

        for (var wrong = -1; wrong <= 4 * RfcLeaves.Length; wrong++)
        {
            if (wrong == treeSize)
            {
                continue;
            }

            var sameShape = leafIndex < wrong && PathShape(leafIndex, wrong) == shape;
            var verified = MerkleTree.Verify(RfcLeaves[leafIndex], proof with { TreeSize = wrong }, tree.Root.Span);

            Assert.True(sameShape == verified, $"tree_size {wrong}: forma uguale {sameShape}, verifica {verified}");
        }

        // Due dimensioni che cambiano la forma per ogni foglia: l'albero che finisce
        // prima della foglia, e quello grande il doppio, dove il percorso ha un
        // elemento in più.
        Assert.False(MerkleTree.Verify(RfcLeaves[leafIndex], proof with { TreeSize = leafIndex }, tree.Root.Span));
        Assert.False(MerkleTree.Verify(RfcLeaves[leafIndex], proof with { TreeSize = 2 * treeSize }, tree.Root.Span));
    }

    [Theory]
    [MemberData(nameof(EveryLeafOfEveryRfcTree))]
    public void InclusionProof_FailsWithAPathElementAddedOrRemoved(int treeSize, int leafIndex)
    {
        var (tree, proof) = Prove(treeSize, leafIndex);
        var extra = SHA256.HashData("un elemento in più"u8);

        // Un elemento in più in ogni posizione, dall'inizio alla fine del percorso.
        for (var position = 0; position <= proof.AuditPath.Count; position++)
        {
            ReadOnlyMemory<byte>[] longer = [.. proof.AuditPath.Take(position), extra, .. proof.AuditPath.Skip(position)];

            Assert.False(
                MerkleTree.Verify(RfcLeaves[leafIndex], proof with { AuditPath = longer }, tree.Root.Span),
                $"elemento aggiunto in posizione {position}");
        }

        // Anche un elemento vero del percorso, ripetuto in fondo, è un elemento in più.
        if (proof.AuditPath.Count > 0)
        {
            ReadOnlyMemory<byte>[] repeated = [.. proof.AuditPath, proof.AuditPath[^1]];

            Assert.False(MerkleTree.Verify(RfcLeaves[leafIndex], proof with { AuditPath = repeated }, tree.Root.Span));
        }

        for (var position = 0; position < proof.AuditPath.Count; position++)
        {
            ReadOnlyMemory<byte>[] shorter = [.. proof.AuditPath.Take(position), .. proof.AuditPath.Skip(position + 1)];

            Assert.False(
                MerkleTree.Verify(RfcLeaves[leafIndex], proof with { AuditPath = shorter }, tree.Root.Span),
                $"elemento {position} tolto");
        }
    }

    [Theory]
    [MemberData(nameof(EveryLeafOfEveryRfcTree))]
    public void InclusionProof_FailsForAnotherLeaf_AndForAnotherRoot(int treeSize, int leafIndex)
    {
        var (tree, proof) = Prove(treeSize, leafIndex);
        var otherRoot = tree.Root.ToArray();
        otherRoot[^1] ^= 0x01;

        Assert.False(MerkleTree.Verify([.. RfcLeaves[leafIndex], 0x00], proof, tree.Root.Span));
        Assert.False(MerkleTree.Verify(RfcLeaves[leafIndex], proof, otherRoot));
        Assert.False(MerkleTree.Verify(RfcLeaves[leafIndex], proof, tree.Root.Span[..^1]));
    }

    [Fact]
    public void InclusionProof_FailsWithAPathElementThatIsNot32BytesLong()
    {
        var (tree, proof) = Prove(treeSize: 8, leafIndex: 3);
        var first = proof.AuditPath[0];

        foreach (var wrongLength in new[] { first[..^1], ReadOnlyMemory<byte>.Empty, new byte[33] })
        {
            var tampered = proof with { AuditPath = Replace(proof.AuditPath, 0, wrongLength) };

            Assert.False(MerkleTree.Verify(RfcLeaves[3], tampered, tree.Root.Span));
        }
    }

    [Fact]
    public void TheTwoHashesUnderAnInnerNode_DoNotPassAsALeaf()
    {
        // Senza i prefissi 0x00 e 0x01, la coppia dei due hash figli sarebbe una
        // "foglia" con la stessa radice dell'albero da due foglie.
        var two = MerkleTree.Build(RfcLeaves[..2]);
        var children = new byte[2 * MerkleTree.HashLength];
        MerkleTree.Build(RfcLeaves[..1]).Root.CopyTo(children);
        MerkleTree.Build(RfcLeaves[1..2]).Root.CopyTo(children.AsMemory(MerkleTree.HashLength));

        var forged = MerkleTree.Build([children]);

        Assert.False(forged.Root.Span.SequenceEqual(two.Root.Span));
        Assert.False(MerkleTree.Verify(children, forged.GetProof(0), two.Root.Span));
    }

    [Fact]
    public void Build_WithoutLeaves_Throws()
    {
        Assert.Throws<ArgumentException>(() => MerkleTree.Build([]));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void GetProof_OutsideTheTree_Throws(int leafIndex)
    {
        var tree = MerkleTree.Build(RfcLeaves[..3]);

        Assert.Throws<ArgumentOutOfRangeException>(() => tree.GetProof(leafIndex));
    }

    [Fact]
    public void TheTree_DoesNotDependOnTheArraysItWasBuiltFrom()
    {
        var leaves = RfcLeaves[..5].Select(leaf => leaf.ToArray()).ToArray();
        var tree = MerkleTree.Build(leaves);
        var root = Convert.ToHexStringLower(tree.Root.Span);

        leaves[2][0] ^= 0xff;

        Assert.Equal(root, Convert.ToHexStringLower(tree.Root.Span));
        Assert.True(MerkleTree.Verify(RfcLeaves[2], tree.GetProof(2), tree.Root.Span));
    }

    private static (MerkleTree Tree, MerkleProof Proof) Prove(int treeSize, int leafIndex)
    {
        var tree = MerkleTree.Build(RfcLeaves[..treeSize]);
        return (tree, tree.GetProof(leafIndex));
    }

    private static ReadOnlyMemory<byte>[] Replace(
        IReadOnlyList<ReadOnlyMemory<byte>> path, int index, ReadOnlyMemory<byte> element)
    {
        var replaced = path.ToArray();
        replaced[index] = element;
        return replaced;
    }

    /// <summary>
    /// I lati dei fratelli lungo il percorso di una foglia, dal basso verso la
    /// radice, secondo la definizione ricorsiva di RFC 9162, sezione 2.1.3.1: "R"
    /// se il fratello sta a destra, "L" se sta a sinistra. È scritta apposta in un
    /// altro modo rispetto alla verifica, che scorre i bit degli indici.
    /// </summary>
    private static string PathShape(int leafIndex, int treeSize)
    {
        if (treeSize == 1)
        {
            return string.Empty;
        }

        // La più grande potenza di due minore di treeSize.
        var split = 1;
        while (split * 2 < treeSize)
        {
            split *= 2;
        }

        return leafIndex < split
            ? PathShape(leafIndex, split) + "R"
            : PathShape(leafIndex - split, treeSize - split) + "L";
    }
}
