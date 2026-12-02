using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Infrastructure;

/// <summary>
/// Le impostazioni della demo, validate all'avvio insieme al resto della
/// configurazione: Demo:TrustedProxyCount, il numero di proxy davanti all'app, da 0 a
/// 5 e 1 se manca; Demo:MaxRequestsPerDay, il tetto di richieste in 24 ore, da 1 a
/// 100.000 e 500 se manca.
/// </summary>
public sealed class DemoOptionsTests
{
    private const string TrustedProxyCount = "Demo:TrustedProxyCount";
    private const string MaxRequestsPerDay = "Demo:MaxRequestsPerDay";

    [Theory]
    [InlineData(null, 1)]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    [InlineData("5", 5)]
    public void TrustedProxyCount_FromZeroToFive_PassesStartup_AndIsOneWhenMissing(string? setting, int expected)
    {
        using var provider = BuildProvider(TrustedProxyCount, setting);

        provider.GetRequiredService<IStartupValidator>().Validate();

        Assert.Equal(expected, provider.GetRequiredService<IOptions<DemoOptions>>().Value.TrustedProxyCount);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("6")]
    [InlineData("100")]
    public void TrustedProxyCount_OutsideZeroToFive_FailsAtStartup_NamingTheSetting(string setting)
    {
        using var provider = BuildProvider(TrustedProxyCount, setting);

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
        using var provider = BuildProvider(TrustedProxyCount, setting);

        var ex = Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains("Demo:TrustedProxyCount", ex.Message);
    }

    [Theory]
    [InlineData(null, 500)]
    [InlineData("1", 1)]
    [InlineData("500", 500)]
    [InlineData("100000", 100_000)]
    public void MaxRequestsPerDay_FromOneToOneHundredThousand_PassesStartup_AndIs500WhenMissing(
        string? setting, int expected)
    {
        using var provider = BuildProvider(MaxRequestsPerDay, setting);

        provider.GetRequiredService<IStartupValidator>().Validate();

        Assert.Equal(expected, provider.GetRequiredService<IOptions<DemoOptions>>().Value.MaxRequestsPerDay);
    }

    [Theory]
    // Con 0 la demo rifiuterebbe ogni richiesta: per spegnerla non è questa la strada.
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("100001")]
    [InlineData("2147483647")]
    public void MaxRequestsPerDay_OutsideOneToOneHundredThousand_FailsAtStartup_NamingTheSetting(string setting)
    {
        using var provider = BuildProvider(MaxRequestsPerDay, setting);

        var ex = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Equal(typeof(DemoOptions), ex.OptionsType);
        Assert.Contains("Demo:MaxRequestsPerDay deve essere tra 1 e 100000", Assert.Single(ex.Failures));
    }

    [Theory]
    [InlineData("molte")]
    [InlineData("499.5")]
    // Un'impostazione lasciata vuota non diventa 0, né resta 500 in silenzio.
    [InlineData("")]
    public void MaxRequestsPerDay_ThatIsNotAWholeNumber_FailsAtStartup(string setting)
    {
        using var provider = BuildProvider(MaxRequestsPerDay, setting);

        var ex = Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains("Demo:MaxRequestsPerDay", ex.Message);
    }

    /// <summary>
    /// L'app con una configurazione per il resto valida, così che l'avvio dipenda
    /// solo dall'impostazione della demo indicata.
    /// </summary>
    private static ServiceProvider BuildProvider(string key, string? value)
    {
        var settings = TestSettings.Minimal();
        // Senza valore l'impostazione manca del tutto, come una variabile d'ambiente non definita.
        if (value is not null)
        {
            settings[key] = value;
        }

        return TestSettings.BuildProvider(settings);
    }
}
