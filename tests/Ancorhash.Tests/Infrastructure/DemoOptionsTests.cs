using Ancorhash.Infrastructure;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Infrastructure;

/// <summary>
/// Demo:TrustedProxyCount, il numero di proxy davanti all'app: da 0 a 5, 1 se manca,
/// validato all'avvio insieme al resto della configurazione.
/// </summary>
public sealed class DemoOptionsTests
{
    [Theory]
    [InlineData(null, 1)]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    [InlineData("5", 5)]
    public void TrustedProxyCount_FromZeroToFive_PassesStartup_AndIsOneWhenMissing(string? setting, int expected)
    {
        using var provider = BuildProvider(setting);

        provider.GetRequiredService<IStartupValidator>().Validate();

        Assert.Equal(expected, provider.GetRequiredService<IOptions<DemoOptions>>().Value.TrustedProxyCount);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("6")]
    [InlineData("100")]
    public void TrustedProxyCount_OutsideZeroToFive_FailsAtStartup_NamingTheSetting(string setting)
    {
        using var provider = BuildProvider(setting);

        var ex = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Equal(typeof(DemoOptions), ex.OptionsType);
        Assert.Contains("Demo:TrustedProxyCount deve essere tra 0 e 5", Assert.Single(ex.Failures));
    }

    [Theory]
    [InlineData("due")]
    [InlineData("1.5")]
    // Un'impostazione lasciata vuota non diventa 0, che spegnerebbe l'header.
    [InlineData("")]
    public void TrustedProxyCount_ThatIsNotAWholeNumber_FailsAtStartup(string setting)
    {
        using var provider = BuildProvider(setting);

        var ex = Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains("Demo:TrustedProxyCount", ex.Message);
    }

    /// <summary>
    /// L'app con una configurazione per il resto valida, così che l'avvio dipenda
    /// solo da Demo:TrustedProxyCount.
    /// </summary>
    private static ServiceProvider BuildProvider(string? trustedProxyCount)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Blockchain:Relayer:KeyVaultUri"] = "https://ancorhash-test.vault.azure.net/",
            ["Blockchain:Relayer:KeyName"] = "ancorhash-relayer",
            ["Blockchain:RegistryAddress"] = "0x929673BD5629c84453aA1d2d733aA31836E62fCE",
            ["Blockchain:Networks:11155111:RpcUrl"] = "https://sepolia.example.org",
            ["Blockchain:Networks:11155111:IsTestnet"] = "true",
            ["AI:Endpoint"] = "https://ancorhash-test.cognitiveservices.azure.com/",
            ["Turnstile:SecretKey"] = "1x0000000000000000000000000000000AA",
            ["Api:KeyHashes"] = TestApiKeys.Hash,
        };
        // Senza valore l'impostazione manca del tutto, come una variabile d'ambiente non definita.
        if (trustedProxyCount is not null)
        {
            settings["Demo:TrustedProxyCount"] = trustedProxyCount;
        }

        return new ServiceCollection()
            .AddLogging()
            .AddAncorhashInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();
    }
}
