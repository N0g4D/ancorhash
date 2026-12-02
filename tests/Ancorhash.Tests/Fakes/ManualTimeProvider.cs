using Microsoft.Extensions.Internal;

namespace Ancorhash.Tests.Fakes;

/// <summary>
/// Orologio fermo che avanza solo quando lo dice il test. È anche l'orologio di una
/// MemoryCache (<see cref="ISystemClock"/>), per far scadere le sue voci.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider, ISystemClock
{
    private DateTimeOffset _now = new(2026, 11, 22, 10, 0, 0, TimeSpan.Zero);

    DateTimeOffset ISystemClock.UtcNow => _now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now += delta;
}
