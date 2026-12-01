using System.Security.Cryptography;
using System.Text.Json;
using Ancorhash.Api.Functions;
using Ancorhash.Core.Merkle;
using Ancorhash.Core.Models;
using Ancorhash.Infrastructure.Blockchain.Registry;
using Ancorhash.Tests.Api;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Nethereum.Contracts;

namespace Ancorhash.Tests.Integration;

/// <summary>
/// Un run di output sopra il relayer reale e il registry su anvil: sul registry va
/// un solo record, la radice dell'albero di Merkle, qualunque sia il numero degli
/// output. I test che si aspettano una receipt usano il timeout predefinito di
/// <see cref="AnvilFixture.CreateRelayer"/>: anvil mina in modo asincrono, e con un
/// timeout di un secondo la receipt verrebbe letta una volta sola (vedi
/// PendingAnchoringTests).
/// </summary>
[Collection(AnvilCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RunAnchoringTests(AnvilFixture anvil)
{
    private const int ChainId = AnvilFixture.ChainId;

    [Fact]
    public async Task ARunOfTenOutputs_SendsOneTransaction_ThatRecordsTheRoot_AndNothingForTheSingleDigests()
    {
        SkipWithoutAnvil();
        var api = anvil.CreateNotarizeFunction(anvil.CreateRelayer());
        var digests = RandomDigests(10);
        var nonceBefore = await anvil.GetNonceAsync(anvil.RelayerAddress);

        var (status, body) = await PostRunAsync(api, digests);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal("success", body.GetProperty("status").GetString());
        Assert.False(body.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(digests.Length, body.GetProperty("tree_size").GetInt32());
        Assert.Equal(anvil.RegistryAddress, body.GetProperty("registry").GetString());
        Assert.Equal(anvil.RelayerAddress, body.GetProperty("anchorer").GetString());

        // Una transazione sola, con un solo evento Anchored: quello della radice.
        Assert.Equal(nonceBefore + 1, await anvil.GetNonceAsync(anvil.RelayerAddress));
        var root = ParseDigest(body.GetProperty("root"));
        var transactionHash = body.GetProperty("tx_hash").GetString();
        var transaction = await anvil.Web3.Eth.Transactions.GetTransactionReceipt.SendRequestAsync(transactionHash);
        Assert.Equal(anvil.RegistryAddress, transaction.To, ignoreCase: true);
        var anchored = Assert.Single(transaction.DecodeAllEvents<AnchoredEventDTO>());
        Assert.Equal(root, Digest.FromBytes(anchored.Event.Digest));

        // anchoredAt(root, relayer) è l'orario di ogni ricevuta, e ogni prova porta
        // dal digest alla radice. Per i singoli digest sul registry non c'è niente.
        var anchoredAt = await anvil.GetAnchoredAtAsync(root, anvil.RelayerAddress);
        Assert.NotEqual(0L, anchoredAt);
        Assert.Equal(anchoredAt, body.GetProperty("anchored_at_unix").GetInt64());
        var receipts = body.GetProperty("receipts").EnumerateArray().ToList();
        Assert.Equal(digests.Length, receipts.Count);
        foreach (var (digest, receipt) in digests.Zip(receipts))
        {
            Assert.Equal(digest.ToString(), receipt.GetProperty("digest").GetString());
            Assert.Equal(root.ToString(), receipt.GetProperty("root").GetString());
            Assert.Equal(anchoredAt, receipt.GetProperty("anchored_at_unix").GetInt64());
            Assert.Equal(transactionHash, receipt.GetProperty("tx_hash").GetString());
            Assert.True(MerkleTree.Verify(digest.ToArray(), ProofOf(receipt), root.ToArray()));
            Assert.Equal(0L, await anvil.GetAnchoredAtAsync(digest, anvil.RelayerAddress));
        }
    }

    [Fact]
    public async Task TheSameRunAgain_InAnotherOrder_Returns200AlreadyAnchored_WithTheSameRootAndReceipts_AndSendsNothing()
    {
        SkipWithoutAnvil();
        var api = anvil.CreateNotarizeFunction(anvil.CreateRelayer());
        var digests = RandomDigests(10);
        var (_, first) = await PostRunAsync(api, digests);
        var nonceAfterFirst = await anvil.GetNonceAsync(anvil.RelayerAddress);
        Digest[] reordered = [.. digests[6..], .. digests[..6].Reverse()];

        var (status, second) = await PostRunAsync(api, reordered);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal("success", second.GetProperty("status").GetString());
        Assert.True(second.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("tx_hash").ValueKind);
        Assert.Equal(first.GetProperty("root").GetString(), second.GetProperty("root").GetString());
        Assert.Equal(first.GetProperty("anchored_at").GetString(), second.GetProperty("anchored_at").GetString());
        Assert.Equal(nonceAfterFirst, await anvil.GetNonceAsync(anvil.RelayerAddress));

        // Le ricevute del primo run, nell'ordine della nuova richiesta. Cambia solo
        // la transazione: per una radice già ancorata non ce n'è una.
        var issued = first.GetProperty("receipts").EnumerateArray()
            .ToDictionary(receipt => receipt.GetProperty("digest").GetString()!);
        var receipts = second.GetProperty("receipts").EnumerateArray().ToList();
        Assert.Equal(
            reordered.Select(digest => digest.ToString()),
            receipts.Select(receipt => receipt.GetProperty("digest").GetString()));
        foreach (var receipt in receipts)
        {
            var original = issued[receipt.GetProperty("digest").GetString()!];
            foreach (var same in new[]
            {
                "version", "document_id", "proof", "root", "chain_id", "registry", "anchorer", "anchored_at", "anchored_at_unix",
            })
            {
                Assert.True(
                    JsonElement.DeepEquals(original.GetProperty(same), receipt.GetProperty(same)),
                    $"{same} di {receipt.GetProperty("document_id").GetString()}");
            }

            Assert.NotNull(original.GetProperty("tx_hash").GetString());
            Assert.Equal(JsonValueKind.Null, receipt.GetProperty("tx_hash").ValueKind);
            Assert.Equal(JsonValueKind.Null, receipt.GetProperty("explorer_url").ValueKind);
        }
    }

    [Fact]
    public async Task ARunWhileAnvilDoesNotMine_Returns202WithTheProofsAlreadyFinal_AndTheSameRequestLaterReturns200WithTheTime_AndSendsNothing()
    {
        SkipWithoutAnvil();

        // Nessuna delle due richieste si aspetta una receipt: la prima perché anvil non
        // mina, la seconda perché trova la radice già ancorata. Per questo qui il
        // timeout della receipt è di un secondo, quanto dura l'attesa a vuoto della prima.
        var api = anvil.CreateNotarizeFunction(anvil.CreateRelayer(receiptTimeoutSeconds: 1));
        var digests = RandomDigests(5);
        var nonceBefore = await anvil.GetNonceAsync(anvil.RelayerAddress);

        FunctionResponse pending;
        await anvil.SetAutomineAsync(false);
        try
        {
            pending = await PostRunAsync(api, digests);

            // Il nonce "pending" conta anche le transazioni in mempool: una sola.
            Assert.Equal(nonceBefore + 1, await anvil.GetNonceAsync(anvil.RelayerAddress));
        }
        finally
        {
            await anvil.MineAsync();
            await anvil.SetAutomineAsync(true);
        }

        Assert.Equal(StatusCodes.Status202Accepted, pending.Status);
        Assert.Equal("pending", pending.Body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, pending.Body.GetProperty("anchored_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, pending.Body.GetProperty("anchored_at_unix").ValueKind);
        Assert.NotNull(pending.Body.GetProperty("tx_hash").GetString());

        var later = await PostRunAsync(api, digests);

        Assert.Equal(StatusCodes.Status200OK, later.Status);
        Assert.Equal("success", later.Body.GetProperty("status").GetString());
        Assert.True(later.Body.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(pending.Body.GetProperty("root").GetString(), later.Body.GetProperty("root").GetString());
        var root = ParseDigest(later.Body.GetProperty("root"));
        var anchoredAt = await anvil.GetAnchoredAtAsync(root, anvil.RelayerAddress);
        Assert.NotEqual(0L, anchoredAt);
        Assert.Equal(anchoredAt, later.Body.GetProperty("anchored_at_unix").GetInt64());
        Assert.Equal(nonceBefore + 1, await anvil.GetNonceAsync(anvil.RelayerAddress));

        // Le prove del 202 erano già quelle definitive: nel 200 c'è in più solo l'orario.
        var pendingReceipts = pending.Body.GetProperty("receipts").EnumerateArray().ToList();
        var laterReceipts = later.Body.GetProperty("receipts").EnumerateArray().ToList();
        Assert.Equal(digests.Length, pendingReceipts.Count);
        Assert.Equal(digests.Length, laterReceipts.Count);
        foreach (var (digest, (early, final)) in digests.Zip(pendingReceipts.Zip(laterReceipts)))
        {
            Assert.Equal(JsonValueKind.Null, early.GetProperty("anchored_at_unix").ValueKind);
            Assert.True(JsonElement.DeepEquals(early.GetProperty("proof"), final.GetProperty("proof")));
            Assert.True(MerkleTree.Verify(digest.ToArray(), ProofOf(early), root.ToArray()));
            Assert.Equal(anchoredAt, final.GetProperty("anchored_at_unix").GetInt64());
        }
    }

    /// <summary>Il run dei digest, con un document_id che dipende solo dal digest.</summary>
    private static Task<FunctionResponse> PostRunAsync(NotarizeFunction api, IEnumerable<Digest> digests) =>
        FunctionHttp.PostJsonAsync(
            api.RunBatchAsync,
            new
            {
                items = digests.Select(digest => new
                {
                    document_id = $"output-{digest.ToString()[2..10]}.csv",
                    document_hash = digest.ToString(),
                }),
                chain_id = ChainId,
            },
            TestApiKeys.Header);

    /// <summary>La prova di una ricevuta, riletta dal JSON come farebbe un verificatore.</summary>
    private static MerkleProof ProofOf(JsonElement receipt)
    {
        var proof = receipt.GetProperty("proof");
        Assert.Equal(MerkleTree.Algorithm, proof.GetProperty("algorithm").GetString());
        return new MerkleProof(
            proof.GetProperty("leaf_index").GetInt32(),
            proof.GetProperty("tree_size").GetInt32(),
            proof.GetProperty("audit_path").EnumerateArray()
                .Select(element => (ReadOnlyMemory<byte>)Convert.FromHexString(element.GetString()![2..]))
                .ToArray());
    }

    private static Digest ParseDigest(JsonElement json) =>
        Digest.TryParse(json.GetString(), out var digest)
            ? digest
            : throw new FormatException($"{json} non è un digest.");

    private void SkipWithoutAnvil() =>
        Assert.SkipWhen(anvil.SkipReason is not null, anvil.SkipReason ?? string.Empty);

    private static Digest[] RandomDigests(int count) =>
        Enumerable.Range(0, count)
            .Select(_ => Digest.FromBytes(RandomNumberGenerator.GetBytes(Digest.Length)))
            .ToArray();
}
