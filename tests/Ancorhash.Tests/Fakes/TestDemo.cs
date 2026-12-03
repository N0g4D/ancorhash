using Ancorhash.Api.Http;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Fakes;

/// <summary>Quello che serve alla Function della demo oltre ai servizi finti: il tetto giornaliero e i suoi contatori.</summary>
internal static class TestDemo
{
    /// <summary>
    /// Le impostazioni della demo con il tetto giornaliero indicato; senza, quello
    /// predefinito di <see cref="DemoOptions"/>.
    /// </summary>
    public static IOptions<DemoOptions> Options(int? maxRequestsPerDay = null) =>
        Microsoft.Extensions.Options.Options.Create(maxRequestsPerDay is { } ceiling
            ? new DemoOptions { MaxRequestsPerDay = ceiling }
            : new DemoOptions());

    /// <summary>
    /// Un rate limiter con contatori suoi. Con un orologio manuale lo seguono sia
    /// Retry-After sia la scadenza delle finestre, che è quella delle voci della cache.
    /// </summary>
    public static FixedWindowRateLimiter RateLimiter(ManualTimeProvider? clock = null) => clock is null
        ? new FixedWindowRateLimiter(new MemoryCache(new MemoryCacheOptions()), TimeProvider.System)
        : new FixedWindowRateLimiter(new MemoryCache(new MemoryCacheOptions { Clock = clock }), clock);
}
