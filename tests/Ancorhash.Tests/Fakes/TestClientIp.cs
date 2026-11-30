using Ancorhash.Api.Http;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Fakes;

internal static class TestClientIp
{
    /// <summary>
    /// Il resolver dell'indirizzo del client con il numero di proxy indicato davanti
    /// all'app; senza, quello predefinito di <see cref="DemoOptions"/>.
    /// </summary>
    public static ClientIpResolver Resolver(int? trustedProxyCount = null) =>
        new(Options.Create(trustedProxyCount is { } count
            ? new DemoOptions { TrustedProxyCount = count }
            : new DemoOptions()));
}
