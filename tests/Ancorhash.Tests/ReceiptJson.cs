using System.Text.Json;
using Ancorhash.Core.Merkle;

namespace Ancorhash.Tests;

/// <summary>
/// Le ricevute come le legge chi le verifica: dal JSON, campo per campo, senza i
/// tipi dell'API.
/// </summary>
internal static class ReceiptJson
{
    /// <summary>La prova di inclusione di una ricevuta.</summary>
    public static MerkleProof ProofOf(JsonElement receipt)
    {
        var proof = receipt.GetProperty("proof");
        Assert.Equal("rfc9162-sha256", proof.GetProperty("algorithm").GetString());
        return new MerkleProof(
            proof.GetProperty("leaf_index").GetInt32(),
            proof.GetProperty("tree_size").GetInt32(),
            proof.GetProperty("audit_path").EnumerateArray()
                .Select(element => (ReadOnlyMemory<byte>)Convert.FromHexString(element.GetString()![2..]))
                .ToArray());
    }

    /// <summary>
    /// La ricevuta ha la prova di un run di un solo output: la foglia 0 di un albero
    /// di una foglia, con un audit path vuoto. Un array vuoto, non null: il
    /// verificatore vuole il campo.
    /// </summary>
    public static void AssertProofOfATreeOfOne(JsonElement receipt)
    {
        var proof = receipt.GetProperty("proof");
        Assert.Equal(
            ["algorithm", "leaf_index", "tree_size", "audit_path"],
            proof.EnumerateObject().Select(property => property.Name));
        Assert.Equal("rfc9162-sha256", proof.GetProperty("algorithm").GetString());
        Assert.Equal(0, proof.GetProperty("leaf_index").GetInt32());
        Assert.Equal(1, proof.GetProperty("tree_size").GetInt32());
        Assert.Equal(JsonValueKind.Array, proof.GetProperty("audit_path").ValueKind);
        Assert.Equal(0, proof.GetProperty("audit_path").GetArrayLength());
    }
}
