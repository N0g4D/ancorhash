using Ancorhash.Api.Http;
using Ancorhash.Tests.Fakes;
using Microsoft.Extensions.Caching.Memory;

namespace Ancorhash.Tests.Api;

public sealed class FixedWindowRateLimiterTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly ManualTimeProvider _clock = new();
    private readonly FixedWindowRateLimiter _limiter;

    public FixedWindowRateLimiterTests() =>
        _limiter = new FixedWindowRateLimiter(new MemoryCache(new MemoryCacheOptions()), _clock);

    [Fact]
    public void EachPartitionHasItsOwnLimit_AndRetryAfterIsWhatIsLeftOfTheWindow()
    {
        Assert.True(_limiter.TryAcquire("a", 2, Window, out _));
        Assert.True(_limiter.TryAcquire("a", 2, Window, out _));

        _clock.Advance(TimeSpan.FromSeconds(20));
        Assert.False(_limiter.TryAcquire("a", 2, Window, out var retryAfter));
        Assert.Equal(TimeSpan.FromSeconds(40), retryAfter);
        Assert.Equal("40", FixedWindowRateLimiter.ToRetryAfterHeader(retryAfter));

        Assert.True(_limiter.TryAcquire("b", 2, Window, out _));
    }

    [Fact]
    public void ABurstOfConcurrentRequestsAtTheStartOfAWindow_DoesNotExceedTheLimit()
    {
        // Più partizioni, perché la corsa è solo sulla prima richiesta di ognuna:
        // senza un lock ogni richiesta concorrente creerebbe il proprio contatore.
        const int Limit = 5;
        var allowedByPartition = new int[40];

        Parallel.For(0, allowedByPartition.Length * 64, i =>
        {
            var partition = i % allowedByPartition.Length;
            if (_limiter.TryAcquire($"burst-{partition}", Limit, Window, out _))
            {
                Interlocked.Increment(ref allowedByPartition[partition]);
            }
        });

        Assert.All(allowedByPartition, allowed => Assert.Equal(Limit, allowed));
    }

    [Theory]
    [InlineData(0, "1")]
    [InlineData(0.2, "1")]
    [InlineData(1.2, "2")]
    [InlineData(60, "60")]
    public void RetryAfter_IsWholeSeconds_RoundedUp_AndAtLeastOne(double seconds, string header)
    {
        Assert.Equal(header, FixedWindowRateLimiter.ToRetryAfterHeader(TimeSpan.FromSeconds(seconds)));
    }
}
