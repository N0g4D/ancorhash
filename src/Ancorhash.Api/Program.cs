using Ancorhash.Api.Http;
using Ancorhash.Api.Middleware;
using Ancorhash.Core;
using Ancorhash.Infrastructure;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Logs;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();

// Anti-draining: rate limiting per IP sulla demo pubblica, prima di ogni function.
// Le integrazioni hanno un limite per chiave API, nella loro function.
builder.UseMiddleware<RateLimitingMiddleware>();

// Azure Key Vault come configuration provider per i segreti dell'app: il segreto
// Sezione--Chiave diventa la chiave di configurazione Sezione:Chiave.
// La chiave del relayer non è un segreto ma una chiave secp256k1 che firma senza
// uscire dal vault (Blockchain:Relayer): un segreto Evm--RelayerPrivateKey non va
// creato, e in Azure farebbe fallire l'avvio.
// Auth via DefaultAzureCredential: Managed Identity in cloud, az login in locale.
var keyVaultUri = builder.Configuration["KeyVault:Uri"];
if (!string.IsNullOrWhiteSpace(keyVaultUri))
{
    builder.Configuration.AddAzureKeyVault(
        new Uri(keyVaultUri),
        new DefaultAzureCredential());
}

// host.json imposta telemetryMode=OpenTelemetry: senza un exporter registrato
// i log entrano nella pipeline OTel e non vengono emessi da nessuna parte
// (nessun output su console durante `func start`). Con
// APPLICATIONINSIGHTS_CONNECTION_STRING il worker esporta ad Azure Monitor, che
// legge da sé quell'impostazione; senza, come nello sviluppo locale, alla console.
// Mai entrambi: in Azure l'host raccoglie anche la console del worker, e ogni log
// arriverebbe due volte.
var telemetry = builder.Services.AddOpenTelemetry().UseFunctionsWorkerDefaults();
if (string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    telemetry.WithLogging(logging => logging.AddConsoleExporter());
}
else
{
    telemetry.UseAzureMonitorExporter();
}

builder.Services.AddMemoryCache();
// Contatori in memoria, quindi per istanza: per IP e per l'intera giornata sulla demo,
// per chiave API sulle integrazioni.
builder.Services.AddSingleton<FixedWindowRateLimiter>();
// Chiave API e limite per chiave: lo stesso controllo per ogni endpoint delle integrazioni.
builder.Services.AddSingleton<ApiKeyGate>();
// Indirizzo del client dietro i proxy: dal fondo di X-Forwarded-For (Demo:TrustedProxyCount).
builder.Services.AddSingleton<ClientIpResolver>();

builder.Services
    .AddAncorhashCore()
    .AddAncorhashInfrastructure(builder.Configuration);

builder.Build().Run();
