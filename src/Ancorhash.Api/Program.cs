using Ancorhash.Api;
using Ancorhash.Api.Http;
using Ancorhash.Api.Middleware;
using Ancorhash.Core;
using Ancorhash.Infrastructure;
using Azure.Identity;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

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

// Telemetria OpenTelemetry del worker: ad Azure Monitor se c'è
// APPLICATIONINSIGHTS_CONNECTION_STRING, altrimenti alla console.
builder.Services.AddAncorhashTelemetry(builder.Configuration);

builder.Services.AddMemoryCache();
// Contatori in memoria, quindi per istanza: per IP e per l'intera giornata sulla demo,
// per chiave API sulle integrazioni.
builder.Services.AddSingleton<FixedWindowRateLimiter>();
// Chiave API e limite per chiave: lo stesso controllo per ogni endpoint delle integrazioni.
builder.Services.AddSingleton<ApiKeyGate>();
// Indirizzo di chi chiama: quello della connessione, o l'intestazione che scrive la
// piattaforma se il deployment dice quale (Demo:ClientAddressHeader).
builder.Services.AddSingleton<ClientIpResolver>();

builder.Services
    .AddAncorhashCore()
    .AddAncorhashInfrastructure(builder.Configuration);

builder.Build().Run();
