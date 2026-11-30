using Ancorhash.Api.Http;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Infrastructure.Security;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Fakes;

/// <summary>
/// Chiavi API di prova, generate e hashate con i comandi del README:
/// <c>API_KEY="ahk_$(openssl rand -hex 32)"</c> e
/// <c>printf '%s' "$API_KEY" | openssl dgst -sha256 -r | cut -d' ' -f1</c>.
/// </summary>
internal static class TestApiKeys
{
    public const string Key = "ahk_b63441d0928a8b62df5d2c7027ae1ab65897c16574dbaf424db7c48c216aea81";
    public const string Hash = "79c8c3fa9928a777ed572e3b3bcbcfddd9816eef009dbdb9c3129e1976eb4cbb";

    /// <summary>Identificativo di <see cref="Key"/> nei log: i primi 8 caratteri del suo hash.</summary>
    public const string Id = "79c8c3fa";

    public const string OtherKey = "ahk_1796e0a7aea546402123caef87d51c91074129f39c74888c83552f9110a8c4ba";
    public const string OtherHash = "71fc2a17a9828870d410a1c386b9d7e9ddc397e6344042d589bea3d2923db97a";

    /// <summary>Header con <see cref="Key"/>.</summary>
    public static (string Name, string Value) Header => ("X-Api-Key", Key);

    public static IOptions<ApiKeyOptions> Options(int requestsPerMinutePerKey = 60) =>
        Microsoft.Extensions.Options.Options.Create(new ApiKeyOptions
        {
            KeyHashes = $"{Hash},{OtherHash}",
            RequestsPerMinutePerKey = requestsPerMinutePerKey,
        });

    public static Sha256ApiKeyValidator Validator(IOptions<ApiKeyOptions>? options = null) =>
        new(options ?? Options());

    /// <summary>
    /// Il controllo degli endpoint delle integrazioni con queste chiavi e contatori
    /// suoi: le Function che ricevono la stessa istanza condividono il limite.
    /// </summary>
    public static ApiKeyGate Gate(int requestsPerMinutePerKey = 60, ILogger<ApiKeyGate>? logger = null)
    {
        var options = Options(requestsPerMinutePerKey);
        return new ApiKeyGate(
            Validator(options),
            new FixedWindowRateLimiter(new MemoryCache(new MemoryCacheOptions()), TimeProvider.System),
            TestClientIp.Resolver(),
            options,
            logger ?? NullLogger<ApiKeyGate>.Instance);
    }
}
