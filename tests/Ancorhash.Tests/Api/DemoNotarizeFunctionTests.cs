using Ancorhash.Api.Functions;
using Ancorhash.Api.Middleware;
using Ancorhash.Core.Services;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Ancorhash.Tests.TestVectors;

namespace Ancorhash.Tests.Api;

/// <summary>
/// La demo pubblica, /demo/notarize: anonima, Turnstile prima di tutto, un output
/// per richiesta e solo su reti di test. Come /notarize ancora un run di uno: la
/// radice dell'albero che ha il digest per unica foglia, mai il digest così com'è.
/// </summary>
public sealed class DemoNotarizeFunctionTests
{
    private const int Sepolia = FakeRegistryRelayer.ChainId;
    private const int Mainnet = 1;

    private readonly FakeRegistryRelayer _relayer = new();
    private readonly FakeTurnstileValidator _turnstile = new();
    private readonly LogRecorder _logs = new();
    private readonly DemoNotarizeFunction _function;

    public DemoNotarizeFunctionTests()
    {
        var options = Options.Create(new BlockchainOptions
        {
            RegistryAddress = FakeRegistryRelayer.Registry,
            Networks =
            {
                [Sepolia] = new NetworkConfig
                {
                    RpcUrl = "https://sepolia.example.org",
                    ExplorerUrl = "https://sepolia.etherscan.io/",
                    IsTestnet = true,
                },
                [Mainnet] = new NetworkConfig { RpcUrl = "https://mainnet.example.org", IsTestnet = false },
            },
        });

        _function = new DemoNotarizeFunction(
            new NotarizationService(_relayer, NullLogger<NotarizationService>.Instance),
            _turnstile,
            TestClientIp.Resolver(),
            options,
            _logs.For<DemoNotarizeFunction>());
    }

    [Fact]
    public async Task TheDigestOfAppendixC_OnATestnet_AnchorsTheRootOfARunOfOne_AndReturns200WithTheSameReceiptAsTheApi_WithoutAnApiKey()
    {
        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashBase64, Sepolia));

        // Al relayer arriva un solo valore, la radice dell'appendice C.
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(AncorhashAloneRoot, Assert.Single(Assert.Single(_relayer.Calls)).ToString());

        Assert.Equal(
            [
                "status", "version", "document_id", "digest", "proof", "root", "chain_id", "registry", "anchorer",
                "anchored_at", "anchored_at_unix", "tx_hash", "already_anchored", "explorer_url",
            ],
            body.EnumerateObject().Select(property => property.Name));
        Assert.Equal("success", body.GetProperty("status").GetString());
        Assert.Equal(1, body.GetProperty("version").GetInt32());
        Assert.Equal("report.pdf", body.GetProperty("document_id").GetString());
        Assert.Equal(AncorhashHex, body.GetProperty("digest").GetString());
        ReceiptJson.AssertProofOfATreeOfOne(body);
        Assert.Equal(AncorhashAloneRoot, body.GetProperty("root").GetString());
        Assert.Equal(FakeRegistryRelayer.Anchorer, body.GetProperty("anchorer").GetString());
        Assert.Equal("2026-11-22T10:15:30Z", body.GetProperty("anchored_at").GetString());
        Assert.Equal(FakeRegistryRelayer.TransactionHash(1), body.GetProperty("tx_hash").GetString());
        Assert.Equal(
            "https://sepolia.etherscan.io/tx/" + FakeRegistryRelayer.TransactionHash(1),
            body.GetProperty("explorer_url").GetString());
    }

    [Fact]
    public async Task SameDigestTwice_Returns200BothTimes_AndOneTransaction()
    {
        await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashHex, Sepolia));
        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashHex, Sepolia));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.True(body.GetProperty("already_anchored").GetBoolean());
        Assert.Equal(AncorhashAloneRoot, body.GetProperty("root").GetString());
        Assert.Equal(1, _relayer.TransactionCount);
        Assert.All(_relayer.Calls, call => Assert.Equal(AncorhashAloneRoot, Assert.Single(call).ToString()));
    }

    [Theory]
    [InlineData(Sepolia)]
    [InlineData(Mainnet)]
    public async Task WithoutAValidTurnstileToken_Returns403_BeforeAnyOtherCheck(int chainId)
    {
        var payload = new { document_id = "a.pdf", document_hash = AncorhashHex, chain_id = chainId, turnstile_token = "forged" };

        var (status, _) = await FunctionHttp.PostJsonAsync(_function.RunAsync, payload);

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task AnApiKeyDoesNotReplaceTurnstile()
    {
        var payload = new { document_id = "a.pdf", document_hash = AncorhashHex, chain_id = Sepolia };

        var (status, _) = await FunctionHttp.PostJsonAsync(_function.RunAsync, payload, TestApiKeys.Header);

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task TurnstileAndTheLog_GetTheFullAddressOfTheClient_FromTheTrustedEndOfForwardedFor()
    {
        // Il primo valore lo scrive chi chiama; l'ultimo lo aggiunge il proxy, con la porta.
        var forwardedFor = ("X-Forwarded-For", "9.9.9.9, [2001:db8:1:2:aaaa:bbbb:cccc:dddd]:51234");
        var forged = new { document_id = "a.pdf", document_hash = AncorhashHex, chain_id = Sepolia, turnstile_token = "forged" };

        await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashHex, Sepolia), forwardedFor);
        await FunctionHttp.PostJsonAsync(_function.RunAsync, forged, forwardedFor);
        // Senza header e senza un indirizzo della connessione, come qui nei test: nessun IP.
        await FunctionHttp.PostJsonAsync(_function.RunAsync, forged);

        // L'indirizzo completo, non il /64 su cui si conta il limite.
        Assert.Equal(
            ["2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2:aaaa:bbbb:cccc:dddd", null],
            _turnstile.RemoteIps);
        Assert.Contains("per IP 2001:db8:1:2:aaaa:bbbb:cccc:dddd", _logs.Text);
        Assert.Contains("per IP unknown", _logs.Text);
        Assert.DoesNotContain("9.9.9.9", _logs.Text);
    }

    [Fact]
    public async Task OnANetworkThatIsNotATestnet_Returns400_WithoutTouchingTheChain()
    {
        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashHex, Mainnet));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Contains("reti di test", body.GetProperty("detail").GetString());
        Assert.Contains("/api/v1/notarize", body.GetProperty("detail").GetString());
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task OnAnUnknownNetwork_Returns400()
    {
        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashHex, 5));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Contains("chain_id 5", body.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task InvalidDigest_Returns400()
    {
        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload("abc", Sepolia));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.StartsWith("document_hash", body.GetProperty("detail").GetString());
        Assert.Empty(_relayer.Calls);
    }

    [Theory]
    [InlineData("/api/v1/demo/notarize", true)]
    [InlineData("/api/v1/demo/notarize/", true)]
    [InlineData("/API/V1/Demo/Notarize", true)]
    [InlineData("/api/v1/notarize", false)]
    [InlineData("/api/v1/notarize/batch", false)]
    [InlineData("/api/v1/demo/notarizes", false)]
    [InlineData("/api/v1/demo/chains", false)]
    [InlineData("/api/v1/chains", false)]
    public void TheIpRateLimit_CoversTheAnchoringOfTheDemoOnly(string path, bool limited)
    {
        Assert.Equal(limited, RateLimitingMiddleware.AppliesTo(new PathString(path)));
    }

    private static object Payload(string documentHash, int chainId) => new
    {
        document_id = "report.pdf",
        document_hash = documentHash,
        chain_id = chainId,
        turnstile_token = FakeTurnstileValidator.ValidToken,
    };
}
