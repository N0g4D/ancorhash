using Ancorhash.Api.Functions;
using Ancorhash.Api.Http;
using Ancorhash.Core.Exceptions;
using Ancorhash.Core.Services;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Ancorhash.Tests.TestVectors;

namespace Ancorhash.Tests.Api;

/// <summary>
/// /chains, endpoint delle integrazioni: la stessa chiave API e lo stesso limite di
/// /notarize, poi ogni rete configurata con la stima di costo del relayer.
/// </summary>
public sealed class ChainsFunctionTests
{
    private const int Sepolia = FakeRegistryRelayer.ChainId;
    private const int Mainnet = 1;
    private const int Polygon = 137;

    private static readonly IOptions<BlockchainOptions> Networks = Options.Create(new BlockchainOptions
    {
        RegistryAddress = FakeRegistryRelayer.Registry,
        Networks =
        {
            [Sepolia] = new NetworkConfig
            {
                RpcUrl = "https://sepolia.example.org",
                Name = "Ethereum Sepolia",
                ExplorerUrl = "https://sepolia.etherscan.io/",
                IsTestnet = true,
            },
            [Mainnet] = new NetworkConfig { RpcUrl = "https://mainnet.example.org", Name = "ethereum" },
            // Senza nome: ai client arriva "Chain 137".
            [Polygon] = new NetworkConfig { RpcUrl = "https://polygon.example.org" },
        },
    });

    private readonly FakeRegistryRelayer _relayer = new()
    {
        EstimateCost = chainId => chainId switch
        {
            Mainnet => 1.25m,
            Polygon => 0.004m,
            _ => 0m,
        },
    };

    private readonly LogRecorder _logs = new();

    [Fact]
    public async Task WithAnApiKey_ListsEveryConfiguredNetwork_ByName_WithTheEstimateOfTheRelayer()
    {
        var function = CreateFunction(TestApiKeys.Gate());

        var (status, body) = await FunctionHttp.GetAsync(function.Run, TestApiKeys.Header);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal("success", body.GetProperty("status").GetString());
        var chains = body.GetProperty("chains").EnumerateArray().ToList();
        Assert.Equal(
            [(Polygon, "Chain 137", 0.004m, false), (Mainnet, "ethereum", 1.25m, false), (Sepolia, "Ethereum Sepolia", 0m, true)],
            chains.Select(chain => (
                chain.GetProperty("chain_id").GetInt32(),
                chain.GetProperty("name").GetString(),
                chain.GetProperty("estimated_cost_usd").GetDecimal(),
                chain.GetProperty("is_free").GetBoolean())));
        // Solo dati pubblici: né RPC URL né altro della configurazione.
        Assert.All(chains, chain => Assert.Equal(4, chain.EnumerateObject().Count()));
    }

    [Fact]
    public async Task WhenAnEstimateFails_ThatNetworkIsListedAtCostZero_AndTheFailureIsLogged()
    {
        _relayer.EstimateCost = chainId =>
            chainId == Mainnet ? throw new BlockchainUnavailableException("RPC giù") : 0.004m;
        var function = CreateFunction(TestApiKeys.Gate());

        var (status, body) = await FunctionHttp.GetAsync(function.Run, TestApiKeys.Header);

        Assert.Equal(StatusCodes.Status200OK, status);
        var costs = body.GetProperty("chains").EnumerateArray().ToDictionary(
            chain => chain.GetProperty("chain_id").GetInt32(),
            chain => chain.GetProperty("estimated_cost_usd").GetDecimal());
        Assert.Equal(0m, costs[Mainnet]);
        Assert.Equal(0.004m, costs[Polygon]);
        Assert.Contains("Stima costo non disponibile per chain 1", _logs.Text);
    }

    [Theory]
    // Nessun header, chiave sconosciuta, l'hash al posto della chiave.
    [InlineData]
    [InlineData("ahk_0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData(TestApiKeys.Hash)]
    public async Task WithoutAValidApiKey_Returns401_WithoutAskingTheRelayer(params string[] apiKeys)
    {
        var function = CreateFunction(TestApiKeys.Gate());
        var headers = apiKeys.Select(apiKey => (ApiKeyGate.HeaderName, apiKey)).ToArray();

        var (status, body) = await FunctionHttp.GetAsync(function.Run, headers);

        Assert.Equal(StatusCodes.Status401Unauthorized, status);
        Assert.Equal(
            "Missing or invalid API key: send it in the X-Api-Key header.",
            body.GetProperty("detail").GetString());
        Assert.False(body.TryGetProperty("chains", out _));
        Assert.Empty(_relayer.EstimatedChains);
    }

    [Fact]
    public async Task TheLimitOfAKey_IsOneForAllTheIntegrationEndpoints()
    {
        // Lo stesso controllo, quindi gli stessi contatori, per /notarize e /chains.
        var gate = TestApiKeys.Gate(requestsPerMinutePerKey: 2);
        var chains = CreateFunction(gate);
        var notarize = new NotarizeFunction(
            new NotarizationService(_relayer, NullLogger<NotarizationService>.Instance),
            gate,
            Networks,
            NullLogger<NotarizeFunction>.Instance);
        var payload = new { document_id = "a.pdf", document_hash = AncorhashHex, chain_id = Sepolia };

        var first = await FunctionHttp.PostJsonAsync(notarize.RunAsync, payload, TestApiKeys.Header);
        var second = await FunctionHttp.GetAsync(chains.Run, TestApiKeys.Header);
        var third = await FunctionHttp.GetAsync(chains.Run, TestApiKeys.Header);
        var fourth = await FunctionHttp.PostJsonAsync(notarize.RunAsync, payload, TestApiKeys.Header);
        var otherKey = await FunctionHttp.GetAsync(chains.Run, (ApiKeyGate.HeaderName, TestApiKeys.OtherKey));

        Assert.Equal(StatusCodes.Status200OK, first.Status);
        Assert.Equal(StatusCodes.Status200OK, second.Status);
        Assert.Equal(StatusCodes.Status429TooManyRequests, third.Status);
        Assert.InRange(int.Parse(third.Headers.RetryAfter.ToString()), 1, 60);
        Assert.Equal(StatusCodes.Status429TooManyRequests, fourth.Status);
        Assert.Equal(StatusCodes.Status200OK, otherKey.Status);
        // Le richieste oltre il limite non arrivano al relayer: due elenchi, un ancoraggio.
        Assert.Equal(2 * Networks.Value.Networks.Count, _relayer.EstimatedChains.Count);
        Assert.Single(_relayer.Calls);
    }

    private ChainsFunction CreateFunction(ApiKeyGate gate) =>
        new(Networks, _relayer, gate, _logs.For<ChainsFunction>());
}
