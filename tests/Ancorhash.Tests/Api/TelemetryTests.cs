using Ancorhash.Api;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Api;

/// <summary>
/// Dove va la telemetria del worker: ad Azure Monitor con
/// APPLICATIONINSIGHTS_CONNECTION_STRING, altrimenti alla console. Qui si vede solo
/// come viene configurato l'exporter: che i log arrivino davvero lo dice una prova
/// con l'host di Functions.
/// </summary>
public sealed class TelemetryTests
{
    // Un endpoint locale e chiuso: niente parte, perché nessun servizio viene avviato.
    private const string ConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=http://127.0.0.1:9/";

    [Fact]
    public void WithAConnectionString_EveryLogIsExported_WhateverTheSamplingOfItsTrace()
    {
        using var provider = BuildProvider(ConnectionString);

        var exporter = provider.GetRequiredService<IOptions<AzureMonitorExporterOptions>>().Value;

        // Il default dell'exporter esporta solo i log delle tracce campionate: il log
        // con la causa di un 500, o con l'indirizzo dietro un 429, sparirebbe insieme
        // alla sua traccia.
        Assert.False(exporter.EnableTraceBasedLogsSampler);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void WithoutAConnectionString_TheAzureMonitorExporterIsNotSetUp(string? connectionString)
    {
        using var provider = BuildProvider(connectionString);

        // Senza connection string l'exporter di Azure Monitor farebbe fallire l'avvio.
        Assert.Empty(provider.GetServices<IConfigureOptions<AzureMonitorExporterOptions>>());
    }

    [Fact]
    public void WithAConnectionString_TheAzureMonitorExporterIsSetUp()
    {
        using var provider = BuildProvider(ConnectionString);

        Assert.NotEmpty(provider.GetServices<IConfigureOptions<AzureMonitorExporterOptions>>());
    }

    private static ServiceProvider BuildProvider(string? connectionString)
    {
        var settings = new Dictionary<string, string?>();
        // Senza valore l'impostazione manca del tutto, come una variabile d'ambiente non definita.
        if (connectionString is not null)
        {
            settings[Telemetry.ConnectionStringKey] = connectionString;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(configuration)
            .AddAncorhashTelemetry(configuration)
            .BuildServiceProvider();
    }
}
