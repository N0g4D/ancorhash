using Ancorhash.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ancorhash.Tests.Fakes;

/// <summary>
/// La configurazione con cui l'app parte, e niente di più: la chiave del relayer in
/// Key Vault, il registry, una rete, Turnstile e l'hash di una chiave API. Sono le
/// impostazioni del local.settings.json del README, senza quelle che hanno un
/// valore predefinito.
/// </summary>
internal static class TestSettings
{
    public static Dictionary<string, string?> Minimal() => new()
    {
        ["Blockchain:Relayer:KeyVaultUri"] = "https://ancorhash-test.vault.azure.net/",
        ["Blockchain:Relayer:KeyName"] = "ancorhash-relayer",
        ["Blockchain:RegistryAddress"] = "0x929673BD5629c84453aA1d2d733aA31836E62fCE",
        ["Blockchain:Networks:11155111:RpcUrl"] = "https://sepolia.example.org",
        ["Blockchain:Networks:11155111:IsTestnet"] = "true",
        ["Turnstile:SecretKey"] = "1x0000000000000000000000000000000AA",
        ["Api:KeyHashes"] = TestApiKeys.Hash,
    };

    /// <summary>
    /// I servizi di Infrastructure con queste impostazioni. L'avvio dell'host è
    /// <c>IStartupValidator.Validate()</c>: è lì che ValidateOnStart ferma l'app.
    /// </summary>
    public static ServiceProvider BuildProvider(Dictionary<string, string?> settings) =>
        new ServiceCollection()
            .AddLogging()
            .AddAncorhashInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();
}
