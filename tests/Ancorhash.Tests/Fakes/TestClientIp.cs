using Ancorhash.Api.Http;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Fakes;

internal static class TestClientIp
{
    /// <summary>
    /// L'intestazione in cui la piattaforma scrive l'indirizzo di chi chiama, nei
    /// test che ne configurano una: quella di Azure Functions Flex Consumption.
    /// </summary>
    public const string PlatformHeader = "CLIENT-IP";

    /// <summary>
    /// Il resolver dell'indirizzo di chi chiama con l'intestazione indicata in
    /// Demo:ClientAddressHeader; senza, nessuna, come è predefinito in
    /// <see cref="DemoOptions"/>.
    /// </summary>
    public static ClientIpResolver Resolver(string? clientAddressHeader = null) =>
        new(Options.Create(clientAddressHeader is null
            ? new DemoOptions()
            : new DemoOptions { ClientAddressHeader = clientAddressHeader }));
}
