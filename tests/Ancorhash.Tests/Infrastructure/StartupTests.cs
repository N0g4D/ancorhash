using Ancorhash.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Infrastructure;

/// <summary>
/// L'avvio dell'app con la configurazione minima: ValidateOnStart non deve chiedere
/// niente che il prodotto non usa.
/// </summary>
public sealed class StartupTests
{
    [Fact]
    public void TheApiStarts_WithNoAiSetting()
    {
        var settings = TestSettings.Minimal();
        Assert.DoesNotContain(settings.Keys, key => key.StartsWith("AI:", StringComparison.OrdinalIgnoreCase));

        using var provider = TestSettings.BuildProvider(settings);

        provider.GetRequiredService<IStartupValidator>().Validate();
    }
}
