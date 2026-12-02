using System.Text.Json;
using Ancorhash.Api.Functions;
using Ancorhash.Api.Middleware;
using Ancorhash.Core.Exceptions;
using Ancorhash.Core.Services;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Azure;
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

        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, payload);

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.Equal(
            "The anti-bot check failed. Reload the page and try again.",
            body.GetProperty("detail").GetString());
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
        Assert.Equal(
            "The demo works on test networks only, and the network with chain_id 1 is not one. For other networks use /api/v1/notarize, with an API key.",
            body.GetProperty("detail").GetString());
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task OnAnUnknownNetwork_Returns400()
    {
        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashHex, 5));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("The EVM network with chain_id 5 is not supported.", body.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task InvalidDigest_Returns400()
    {
        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload("abc", Sepolia));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.StartsWith("document_hash must be a 32-byte digest", body.GetProperty("detail").GetString());
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task ADocumentIdOf257Characters_Returns400()
    {
        var payload = new
        {
            document_id = new string('a', 257),
            document_hash = AncorhashHex,
            chain_id = Sepolia,
            turnstile_token = FakeTurnstileValidator.ValidToken,
        };

        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, payload);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("document_id must be at most 256 characters.", body.GetProperty("detail").GetString());
        Assert.Empty(_relayer.Calls);
    }

    [Fact]
    public async Task AFailedTransaction_Returns500WithAFixedMessage_AndTheExceptionGoesOnlyToTheLog()
    {
        _relayer.Failure = new BlockchainTransactionException(
            "La transazione 0xabc è stata revertita (chain 11155111).",
            new InvalidOperationException("execution reverted: ZeroDigest()"));

        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashHex, Sepolia));

        Assert.Equal(StatusCodes.Status500InternalServerError, status);
        Assert.Equal(["status", "detail"], body.EnumerateObject().Select(property => property.Name));
        Assert.Equal(
            "The transaction failed. Sending the same request again is safe.",
            body.GetProperty("detail").GetString());
        Assert.DoesNotContain("revertita", body.GetRawText());
        Assert.DoesNotContain("ZeroDigest", body.GetRawText());
        Assert.Contains("è stata revertita", _logs.Text);
        Assert.Contains("execution reverted: ZeroDigest()", _logs.Text);
    }

    [Fact]
    public async Task AnUnexpectedException_Returns500WithAFixedMessage_AndIsLoggedWithTheException()
    {
        // Un Key Vault che rifiuta la firma: un'eccezione che il relayer non traduce.
        _relayer.Failure = new RequestFailedException(
            403, "Caller is not authorized to perform action on resource. Vault: ancorhash-kv;location=northeurope");

        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashHex, Sepolia));

        Assert.Equal(StatusCodes.Status500InternalServerError, status);
        Assert.Equal(["status", "detail"], body.EnumerateObject().Select(property => property.Name));
        Assert.Equal(
            "Internal error. Sending the same request again is safe.",
            body.GetProperty("detail").GetString());
        Assert.DoesNotContain("authorized", body.GetRawText());
        Assert.DoesNotContain("ancorhash-kv", body.GetRawText());
        Assert.Contains("Error: DemoNotarize: errore inatteso", _logs.Text);
        Assert.Contains("Azure.RequestFailedException", _logs.Text);
        Assert.Contains("Vault: ancorhash-kv", _logs.Text);
    }

    [Fact]
    public async Task WhenTheTurnstileCheckItselfBreaks_Returns500WithTheFixedMessage_AndNothingIsAnchored()
    {
        // Non solo l'ancoraggio: ogni eccezione dell'endpoint finisce nello stesso 500.
        _turnstile.Failure = new JsonException("'<' is an invalid start of a value. Path: $ | LineNumber: 0");

        var (status, body) = await FunctionHttp.PostJsonAsync(_function.RunAsync, Payload(AncorhashHex, Sepolia));

        Assert.Equal(StatusCodes.Status500InternalServerError, status);
        Assert.Equal(
            "Internal error. Sending the same request again is safe.",
            body.GetProperty("detail").GetString());
        Assert.DoesNotContain("invalid start", body.GetRawText());
        Assert.Contains("'<' is an invalid start of a value", _logs.Text);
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
