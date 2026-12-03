using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Ancorhash.Api;

/// <summary>
/// La telemetria del worker. host.json imposta telemetryMode=OpenTelemetry: senza un
/// exporter registrato i log entrano nella pipeline OTel e non vengono emessi da
/// nessuna parte (nessun output su console durante `func start`).
/// </summary>
public static class Telemetry
{
    /// <summary>
    /// L'impostazione che decide dove va la telemetria: la connection string di
    /// Application Insights, che l'exporter di Azure Monitor legge da sé.
    /// </summary>
    public const string ConnectionStringKey = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>
    /// Con <see cref="ConnectionStringKey"/> il worker esporta ad Azure Monitor; senza,
    /// come nello sviluppo locale, alla console. Mai entrambi: in Azure l'host
    /// raccoglie anche la console del worker, e ogni log arriverebbe due volte. E
    /// l'exporter di Azure Monitor senza connection string non parte.
    /// </summary>
    public static IServiceCollection AddAncorhashTelemetry(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var telemetry = services.AddOpenTelemetry().UseFunctionsWorkerDefaults();
        if (string.IsNullOrWhiteSpace(configuration[ConnectionStringKey]))
        {
            telemetry.WithLogging(logging => logging.AddConsoleExporter());
        }
        else
        {
            // Ogni log va esportato, qualunque sia la sorte della sua traccia. Il
            // default dell'exporter (EnableTraceBasedLogsSampler) esporta solo i log
            // scritti dentro una traccia campionata, e se la traccia di una richiesta
            // lo è dipende da chi sta a monte del worker, non da questo codice. Con
            // quel default potrebbero sparire proprio i log che servono: l'eccezione
            // dietro un 500, che al client non arriva, e l'indirizzo dietro un 403 o
            // un 429. Il campionamento delle tracce resta quello predefinito.
            telemetry.UseAzureMonitorExporter(options => options.EnableTraceBasedLogsSampler = false);
        }

        return services;
    }
}
