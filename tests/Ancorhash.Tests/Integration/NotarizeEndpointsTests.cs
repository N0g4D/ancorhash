using System.Security.Cryptography;
using System.Text.Json;
using Ancorhash.Core.Models;
using Ancorhash.Tests.Api;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;

namespace Ancorhash.Tests.Integration;

/// <summary>
/// La demo e /notarize, l'endpoint delle integrazioni per un digest, sopra il relayer
/// reale e il registry su anvil; i run di /notarize/batch sono in RunAnchoringTests.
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

        var (status, body) = await FunctionHttp.PostJsonAsync(demo.RunAsync, DemoPayload(digest));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.False(body.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(anvil.RegistryAddress, body.GetProperty("registry").GetString());
        Assert.Equal(anvil.RelayerAddress, body.GetProperty("anchorer").GetString());
        Assert.Equal(
            await anvil.GetAnchoredAtAsync(digest, anvil.RelayerAddress),
            body.GetProperty("anchored_at_unix").GetInt64());
    }

    [Fact]
    public async Task ApiKeyNotarize_AnchorsTheDigest_AndTheDemoThenFindsTheSameRecord()
    {
        SkipWithoutAnvil();
        var relayer = anvil.CreateRelayer();
        var api = anvil.CreateNotarizeFunction(relayer);
        var demo = anvil.CreateDemoNotarizeFunction(relayer);
        var digest = RandomDigest();
        var payload = new
        {
            document_id = "a.csv",
            document_hash = Convert.ToBase64String(digest.ToArray()),
            chain_id = ChainId,
        };

        var (status, body) = await FunctionHttp.PostJsonAsync(api.RunAsync, payload, TestApiKeys.Header);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.False(body.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(digest.ToString(), body.GetProperty("digest").GetString());
        Assert.Equal(
            await anvil.GetAnchoredAtAsync(digest, anvil.RelayerAddress),
            body.GetProperty("anchored_at_unix").GetInt64());

        // Stesso relayer, stesso anchorer: la demo trova il record e non spende nulla.
        var nonceBefore = await anvil.GetNonceAsync(anvil.RelayerAddress);
        var (demoStatus, demoBody) = await FunctionHttp.PostJsonAsync(demo.RunAsync, DemoPayload(digest));

        Assert.Equal(StatusCodes.Status200OK, demoStatus);
        Assert.True(demoBody.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(JsonValueKind.Null, demoBody.GetProperty("tx_hash").ValueKind);
        Assert.Equal(body.GetProperty("anchored_at").GetString(), demoBody.GetProperty("anchored_at").GetString());
        Assert.Equal(nonceBefore, await anvil.GetNonceAsync(anvil.RelayerAddress));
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
        Assert.Equal(0, await anvil.GetAnchoredAtAsync(digest, anvil.ExternalSignerAddress));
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
