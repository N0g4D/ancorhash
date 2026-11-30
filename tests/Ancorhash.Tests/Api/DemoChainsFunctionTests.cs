using System.Text.Json;
using Ancorhash.Api.Functions;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Api;

/// <summary>
/// /demo/chains: le reti della demo pubblica. Anonima, solo le reti di test, con la
/// stessa forma di /chains, e solo dalla configurazione.
/// </summary>
public sealed class DemoChainsFunctionTests
{
    private const int Sepolia = 11155111;
    private const int Amoy = 80002;
    private const int Mainnet = 1;

    private static readonly IOptions<BlockchainOptions> Networks = Options.Create(new BlockchainOptions
    {
        Networks =
        {
            [Sepolia] = new NetworkConfig { RpcUrl = "https://sepolia.example.org", Name = "Ethereum Sepolia", IsTestnet = true },
            [Mainnet] = new NetworkConfig { RpcUrl = "https://mainnet.example.org", Name = "Ethereum" },
            // Senza nome: ai client arriva "Chain 80002".
            [Amoy] = new NetworkConfig { RpcUrl = "https://amoy.example.org", IsTestnet = true },
        },
    });

    [Fact]
    public async Task ListsOnlyTheTestNetworks_FreeAndAtCostZero_WithoutAKeyOrAToken()
    {
        var (status, body) = await GetAsync(new DemoChainsFunction(Networks));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal("success", body.GetProperty("status").GetString());
        Assert.Equal(
            [(Amoy, "Chain 80002", 0m, true), (Sepolia, "Ethereum Sepolia", 0m, true)],
            body.GetProperty("chains").EnumerateArray().Select(chain => (
                chain.GetProperty("chain_id").GetInt32(),
                chain.GetProperty("name").GetString(),
                chain.GetProperty("estimated_cost_usd").GetDecimal(),
                chain.GetProperty("is_free").GetBoolean())));
    }

    [Fact]
    public async Task HasTheSameResponseShapeAsChains()
    {
        var relayer = new FakeRegistryRelayer();
        var chains = new ChainsFunction(Networks, relayer, TestApiKeys.Gate(), NullLogger<ChainsFunction>.Instance);

        var (_, demo) = await GetAsync(new DemoChainsFunction(Networks));
        var (_, api) = await FunctionHttp.GetAsync(chains.Run, TestApiKeys.Header);

        Assert.Equal(Shape(api), Shape(demo));
        Assert.Equal(
            Shape(api.GetProperty("chains")[0]),
            Shape(demo.GetProperty("chains")[0]));

        // Nomi e tipi dei campi, nell'ordine in cui sono serializzati.
        static IEnumerable<(string, JsonValueKind)> Shape(JsonElement element) =>
            element.EnumerateObject().Select(property => (
                property.Name,
                property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? JsonValueKind.True
                    : property.Value.ValueKind));
    }

    [Fact]
    public async Task WithoutTestNetworks_TheListIsEmpty()
    {
        var onlyMainnet = Options.Create(new BlockchainOptions
        {
            Networks = { [Mainnet] = new NetworkConfig { RpcUrl = "https://mainnet.example.org", Name = "Ethereum" } },
        });

        var (status, body) = await GetAsync(new DemoChainsFunction(onlyMainnet));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(0, body.GetProperty("chains").GetArrayLength());
    }

    [Fact]
    public void ItIsGivenTheConfigurationOnly_SoItCannotCallTheRelayerOrANode()
    {
        var constructor = Assert.Single(typeof(DemoChainsFunction).GetConstructors());

        var dependency = Assert.Single(constructor.GetParameters());
        Assert.Equal(typeof(IOptions<BlockchainOptions>), dependency.ParameterType);
    }

    private static Task<FunctionResponse> GetAsync(DemoChainsFunction function) =>
        FunctionHttp.GetAsync((request, _) => Task.FromResult(function.Run(request)));
}
