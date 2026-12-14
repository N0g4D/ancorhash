using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Infrastructure;

/// <summary>
/// Le impostazioni della demo, validate all'avvio insieme al resto della
/// configurazione: Demo:ClientAddressHeader, il nome dell'intestazione in cui la
/// piattaforma scrive l'indirizzo di chi chiama, vuota se manca; Demo:MaxRequestsPerDay,
/// il tetto di richieste in 24 ore, da 1 a 100.000 e 500 se manca.
/// </summary>
public sealed class DemoOptionsTests
{
    private const string ClientAddressHeader = "Demo:ClientAddressHeader";
    private const string MaxRequestsPerDay = "Demo:MaxRequestsPerDay";

    [Theory]
    // Senza l'impostazione, o lasciata vuota, l'API non legge nessuna intestazione.
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("CLIENT-IP", "CLIENT-IP")]
    [InlineData("client-ip", "client-ip")]
    [InlineData("X-Azure-ClientIP", "X-Azure-ClientIP")]
    [InlineData("CLIENT_IP", "CLIENT_IP")]
    // Ogni carattere che un nome di intestazione può avere.
    [InlineData("!#$%&'*+-.^_`|~09AZaz", "!#$%&'*+-.^_`|~09AZaz")]
    public void ClientAddressHeader_EmptyOrAHeaderName_PassesStartup_AndIsEmptyWhenMissing(
        string? setting, string expected)
    {
        using var provider = BuildProvider(ClientAddressHeader, setting);

        provider.GetRequiredService<IStartupValidator>().Validate();

        Assert.Equal(expected, provider.GetRequiredService<IOptions<DemoOptions>>().Value.ClientAddressHeader);
    }

    [Theory]
    [InlineData("CLIENT IP")]
    [InlineData(" CLIENT-IP")]
    [InlineData("CLIENT-IP ")]
    [InlineData("   ")]
    [InlineData("CLIENT-IP:")]
    // Un'intestazione sola: non una lista.
    [InlineData("CLIENT-IP,X-Forwarded-For")]
    [InlineData("CLIENT-IP, X-Forwarded-For")]
    [InlineData("\"CLIENT-IP\"")]
    [InlineData("(CLIENT-IP)")]
    [InlineData("CLIENT-IP\n")]
    [InlineData("Indirizzo-Più-Vero")]
    public void ClientAddressHeader_ThatIsNotAHeaderName_FailsAtStartup_NamingTheSetting(string setting)
    {
        using var provider = BuildProvider(ClientAddressHeader, setting);

        var ex = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Equal(typeof(DemoOptions), ex.OptionsType);
        Assert.Contains(
            "Demo:ClientAddressHeader deve essere vuota o il nome di un'intestazione HTTP, senza spazi, "
            + "virgole né due punti: è l'intestazione in cui la piattaforma scrive l'indirizzo di chi chiama.",
            Assert.Single(ex.Failures));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    // Nemmeno un valore che prima fermava l'avvio.
    [InlineData("due")]
    [InlineData("")]
    public void TrustedProxyCount_LeftInTheEnvironment_IsIgnored_AndDoesNotStopStartup(string leftover)
    {
        // L'impostazione non esiste più: un'app che ce l'ha ancora deve partire lo stesso.
        using var provider = BuildProvider("Demo:TrustedProxyCount", leftover);

        provider.GetRequiredService<IStartupValidator>().Validate();

        var options = provider.GetRequiredService<IOptions<DemoOptions>>().Value;
        Assert.Equal(string.Empty, options.ClientAddressHeader);
        Assert.Equal(500, options.MaxRequestsPerDay);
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
