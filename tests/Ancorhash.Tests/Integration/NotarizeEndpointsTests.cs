using System.Security.Cryptography;
using System.Text.Json;
using Ancorhash.Core.Models;
using Ancorhash.Infrastructure.Blockchain.Registry;
using Ancorhash.Tests.Api;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Nethereum.Contracts;

namespace Ancorhash.Tests.Integration;

/// <summary>
/// La demo e /notarize, l'endpoint delle integrazioni per un solo output, sopra il
/// relayer reale e il registry su anvil; i run di più output sono in
/// RunAnchoringTests. Un output solo è un run di uno: sul registry va la radice
/// <c>SHA-256(0x00 || digest)</c>, mai il digest del client così com'è.
/// I test che si aspettano una receipt usano il timeout predefinito di
/// <see cref="AnvilFixture.CreateRelayer"/>: anvil mina in modo asincrono, e con un
/// timeout di un secondo la receipt potrebbe non arrivare in tempo (vedi
/// PendingAnchoringTests).
/// </summary>
[Collection(AnvilCollection.Name)]
[Trait("Category", "Integration")]
public sealed class NotarizeEndpointsTests(AnvilFixture anvil)
{
    private const int ChainId = AnvilFixture.ChainId;

    [Fact]
    public async Task Demo_AnchorsOnATestnet_AndTheReceiptMatchesTheRegistry()
    {
        SkipWithoutAnvil();
        var demo = anvil.CreateDemoNotarizeFunction(anvil.CreateRelayer());
        var digest = RandomDigest();
        var root = RunOfOne.RootOf(digest);

        var (status, body) = await FunctionHttp.PostJsonAsync(demo.RunAsync, DemoPayload(digest));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.False(body.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(anvil.RegistryAddress, body.GetProperty("registry").GetString());
        Assert.Equal(anvil.RelayerAddress, body.GetProperty("anchorer").GetString());
        Assert.Equal(root.ToString(), body.GetProperty("root").GetString());
        ReceiptJson.AssertProofOfATreeOfOne(body);

        // Anche la demo registra la radice del run di uno, non il digest.
        var anchoredAt = await anvil.GetAnchoredAtAsync(root, anvil.RelayerAddress);
        Assert.NotEqual(0L, anchoredAt);
        Assert.Equal(anchoredAt, body.GetProperty("anchored_at_unix").GetInt64());
        Assert.Equal(0L, await anvil.GetAnchoredAtAsync(digest, anvil.RelayerAddress));
    }

    [Fact]
    public async Task Notarize_RecordsTheRootOfARunOfOne_UnderTheRelayer_AndNothingForTheDigestItself()
    {
        SkipWithoutAnvil();
        var api = anvil.CreateNotarizeFunction(anvil.CreateRelayer());
        var digest = RandomDigest();
        var root = RunOfOne.RootOf(digest);
        var nonceBefore = await anvil.GetNonceAsync(anvil.RelayerAddress);

        // Il digest nella forma Base64 di Power Automate Desktop.
        var (status, body) = await FunctionHttp.PostJsonAsync(
            api.RunAsync,
            new { document_id = "a.csv", document_hash = Convert.ToBase64String(digest.ToArray()), chain_id = ChainId },
            TestApiKeys.Header);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.False(body.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(digest.ToString(), body.GetProperty("digest").GetString());
        Assert.Equal(root.ToString(), body.GetProperty("root").GetString());
        ReceiptJson.AssertProofOfATreeOfOne(body);
        Assert.Equal(anvil.RegistryAddress, body.GetProperty("registry").GetString());
        Assert.Equal(anvil.RelayerAddress, body.GetProperty("anchorer").GetString());

        // Una transazione sola, con un solo evento Anchored: quello della radice.
        Assert.Equal(nonceBefore + 1, await anvil.GetNonceAsync(anvil.RelayerAddress));
        var transaction = await anvil.Web3.Eth.Transactions.GetTransactionReceipt
            .SendRequestAsync(body.GetProperty("tx_hash").GetString());
        var anchored = Assert.Single(transaction.DecodeAllEvents<AnchoredEventDTO>());
        Assert.Equal(root, Digest.FromBytes(anchored.Event.Digest));

        // Sul registry c'è SHA-256(0x00 || digest), all'orario della ricevuta. Del
        // digest così com'è non c'è nessun record.
        var anchoredAt = await anvil.GetAnchoredAtAsync(root, anvil.RelayerAddress);
        Assert.NotEqual(0L, anchoredAt);
        Assert.Equal(anchoredAt, body.GetProperty("anchored_at_unix").GetInt64());
        Assert.Equal(0L, await anvil.GetAnchoredAtAsync(digest, anvil.RelayerAddress));
    }

    [Fact]
    public async Task TheSameDigestAgain_ToNotarize_ToTheDemo_AndAloneToTheBatch_IsAlreadyAnchoredEachTime_WithTheSameRoot_AndTheNonceDoesNotMove()
    {
        SkipWithoutAnvil();
        var relayer = anvil.CreateRelayer();
        var api = anvil.CreateNotarizeFunction(relayer);
        var demo = anvil.CreateDemoNotarizeFunction(relayer);
        var digest = RandomDigest();
        var single = new { document_id = "a.csv", document_hash = digest.ToString(), chain_id = ChainId };
        var (firstStatus, first) = await FunctionHttp.PostJsonAsync(api.RunAsync, single, TestApiKeys.Header);
        Assert.Equal(StatusCodes.Status200OK, firstStatus);
        Assert.False(first.GetProperty("already_anchored").GetBoolean());
        var nonceAfterFirst = await anvil.GetNonceAsync(anvil.RelayerAddress);

        // Stesso relayer, stesso anchorer, e sempre un run di quel solo digest: lo
        // stesso record, da qualunque endpoint arrivi.
        var again = await FunctionHttp.PostJsonAsync(api.RunAsync, single, TestApiKeys.Header);
        var fromTheDemo = await FunctionHttp.PostJsonAsync(demo.RunAsync, DemoPayload(digest));
        var aloneInABatch = await FunctionHttp.PostJsonAsync(
            api.RunBatchAsync,
            new
            {
                items = new[] { new { document_id = "a.csv", document_hash = digest.ToString() } },
                chain_id = ChainId,
            },
            TestApiKeys.Header);

        foreach (var (status, body) in new[] { again, fromTheDemo, aloneInABatch })
        {
            Assert.Equal(StatusCodes.Status200OK, status);
            Assert.Equal("success", body.GetProperty("status").GetString());
            Assert.True(body.GetProperty("already_anchored").GetBoolean());
            Assert.Equal(JsonValueKind.Null, body.GetProperty("tx_hash").ValueKind);
            Assert.Equal(first.GetProperty("root").GetString(), body.GetProperty("root").GetString());
            Assert.Equal(first.GetProperty("anchored_at_unix").GetInt64(), body.GetProperty("anchored_at_unix").GetInt64());
        }

        // La ricevuta del batch è quella di /notarize: cambia solo la transazione,
        // che per una radice già ancorata non c'è.
        var receipt = Assert.Single(aloneInABatch.Body.GetProperty("receipts").EnumerateArray());
        foreach (var same in new[]
        {
            "version", "document_id", "digest", "proof", "root", "chain_id", "registry", "anchorer", "anchored_at", "anchored_at_unix",
        })
        {
            Assert.True(JsonElement.DeepEquals(first.GetProperty(same), receipt.GetProperty(same)), same);
        }

        Assert.Equal(nonceAfterFirst, await anvil.GetNonceAsync(anvil.RelayerAddress));
    }

    [Fact]
    public async Task WithoutAnApiKey_NothingIsSent()
    {
        SkipWithoutAnvil();
        var api = anvil.CreateNotarizeFunction(anvil.CreateRelayer());
        var digest = RandomDigest();
        var nonceBefore = await anvil.GetNonceAsync(anvil.RelayerAddress);

        var (status, _) = await FunctionHttp.PostJsonAsync(
            api.RunAsync, new { document_id = "a.csv", document_hash = digest.ToString(), chain_id = ChainId });

        Assert.Equal(StatusCodes.Status401Unauthorized, status);
        Assert.Equal(nonceBefore, await anvil.GetNonceAsync(anvil.RelayerAddress));
        Assert.Equal(0, await anvil.GetAnchoredAtAsync(RunOfOne.RootOf(digest), anvil.RelayerAddress));
        Assert.Equal(0, await anvil.GetAnchoredAtAsync(digest, anvil.RelayerAddress));
    }

    [Fact]
    public async Task Demo_OnANetworkThatIsNotATestnet_SendsNothing()
    {
        SkipWithoutAnvil();
        // Una rete che non è una testnet vuole la chiave in Key Vault: qui l'ExternalAccount.
        var relayer = anvil.CreateRelayer(isTestnet: false, account: RelayerAccount.ExternalSigner);
        var demo = anvil.CreateDemoNotarizeFunction(relayer, isTestnet: false);
        var digest = RandomDigest();
        var nonceBefore = await anvil.GetNonceAsync(anvil.ExternalSignerAddress);

        var (status, _) = await FunctionHttp.PostJsonAsync(demo.RunAsync, DemoPayload(digest));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal(nonceBefore, await anvil.GetNonceAsync(anvil.ExternalSignerAddress));
        Assert.Equal(0, await anvil.GetAnchoredAtAsync(RunOfOne.RootOf(digest), anvil.ExternalSignerAddress));
        Assert.Equal(0, await anvil.GetAnchoredAtAsync(digest, anvil.ExternalSignerAddress));
    }

    [Fact]
    public async Task Demo_OverTheDailyCeiling_SendsNothing()
    {
        SkipWithoutAnvil();
        var demo = anvil.CreateDemoNotarizeFunction(anvil.CreateRelayer(), maxRequestsPerDay: 1);
        var (withinTheCeiling, refused) = (RandomDigest(), RandomDigest());

        var (firstStatus, _) = await FunctionHttp.PostJsonAsync(demo.RunAsync, DemoPayload(withinTheCeiling));
        var nonceAfterFirst = await anvil.GetNonceAsync(anvil.RelayerAddress);
        var second = await FunctionHttp.PostJsonAsync(demo.RunAsync, DemoPayload(refused));

        Assert.Equal(StatusCodes.Status200OK, firstStatus);
        Assert.NotEqual(0L, await anvil.GetAnchoredAtAsync(RunOfOne.RootOf(withinTheCeiling), anvil.RelayerAddress));
        Assert.Equal(StatusCodes.Status429TooManyRequests, second.Status);
        Assert.InRange(int.Parse(second.Headers.RetryAfter.ToString()), 1, 86400);
        Assert.Equal(nonceAfterFirst, await anvil.GetNonceAsync(anvil.RelayerAddress));
        Assert.Equal(0L, await anvil.GetAnchoredAtAsync(RunOfOne.RootOf(refused), anvil.RelayerAddress));
    }

    private static object DemoPayload(Digest digest) => new
    {
        document_id = "report.pdf",
        document_hash = digest.ToString(),
        chain_id = ChainId,
        turnstile_token = FakeTurnstileValidator.ValidToken,
    };

    private void SkipWithoutAnvil() =>
        Assert.SkipWhen(anvil.SkipReason is not null, anvil.SkipReason ?? string.Empty);

    private static Digest RandomDigest() => Digest.FromBytes(RandomNumberGenerator.GetBytes(Digest.Length));
}
