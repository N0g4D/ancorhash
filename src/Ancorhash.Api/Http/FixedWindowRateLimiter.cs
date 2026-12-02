using System.Globalization;
using Microsoft.Extensions.Caching.Memory;

namespace Ancorhash.Api.Http;

/// <summary>
/// Rate limit a finestra fissa: ogni partizione (un IP sulla demo, la demo intera
/// per il suo tetto giornaliero, una chiave API sulle integrazioni) ha un contatore
/// in IMemoryCache che scade con la sua finestra. In memoria, quindi per istanza, e
/// da zero quando l'istanza viene riciclata: accettabile su testnet, da rivedere
/// prima di mainnet.
/// </summary>
public sealed class FixedWindowRateLimiter(IMemoryCache cache, TimeProvider timeProvider)
{
    private readonly Lock _gate = new();

    /// <summary>Conta una richiesta nella partizione indicata.</summary>
    /// <param name="partition">
    /// Chiave del contatore, ad esempio <c>demo-ip:203.0.113.7</c> o <c>demo-day</c>. Mai un segreto:
    /// per una chiave API si usa il suo identificativo, ricavato dall'hash.
    /// </param>
    /// <param name="limit">Richieste ammesse nella finestra.</param>
    /// <param name="window">Durata della finestra, che parte dalla prima richiesta.</param>
    /// <param name="retryAfter">Per una richiesta respinta, quanto manca alla fine della finestra.</param>
    /// <returns>True se la richiesta rientra nel limite.</returns>
    public bool TryAcquire(string partition, int limit, TimeSpan window, out TimeSpan retryAfter)
    {
        var now = timeProvider.GetUtcNow();

        // GetOrCreate non è atomico: senza il lock, le richieste concorrenti che
        // aprono una finestra creerebbero ognuna il proprio contatore e passerebbero
        // tutte, qualunque sia il limite. La sezione critica è una lettura e un incremento.
        lock (_gate)
        {
            var counter = cache.GetOrCreate($"rate:{partition}", entry =>
            {
                // La scadenza segue l'orologio della cache, Retry-After quello di
                // TimeProvider: in produzione coincidono, nei test il secondo è finto.
                entry.AbsoluteExpirationRelativeToNow = window;
                return new Counter(now + window);
            })!;

            if (++counter.Count <= limit)
            {
                retryAfter = TimeSpan.Zero;
                return true;
            }

            retryAfter = counter.ResetsAt > now ? counter.ResetsAt - now : TimeSpan.Zero;
            return false;
        }
    }

    /// <summary>Valore dell'header Retry-After: secondi interi, almeno 1.</summary>
    public static string ToRetryAfterHeader(TimeSpan retryAfter) =>
        Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

    /// <summary>Richieste contate in una finestra; letto e scritto solo dentro il lock.</summary>
    private sealed class Counter(DateTimeOffset resetsAt)
    {
        public int Count { get; set; }

        public DateTimeOffset ResetsAt { get; } = resetsAt;
    }
}
