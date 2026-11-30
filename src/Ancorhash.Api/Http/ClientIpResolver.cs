using System.Net;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Ancorhash.Api.Http;

/// <summary>
/// L'indirizzo del client di una richiesta che arriva attraverso dei proxy.
/// X-Forwarded-For non è attendibile per intero: ogni proxy aggiunge in coda
/// l'indirizzo di chi si è connesso a lui, ma l'inizio della lista arriva così come
/// l'ha scritto chi chiama. Contano quindi solo gli ultimi valori, tanti quanti i
/// proxy davanti all'app (Demo:TrustedProxyCount), e l'indirizzo del client è il
/// valore in quella posizione contando da destra. Il primo valore, invece, lo
/// sceglie chi chiama: inventandone uno a ogni richiesta aggirerebbe il limite per IP
/// della demo, e ogni valore creerebbe un contatore in cache.
/// Senza header vale l'indirizzo della connessione, che nel worker isolato non è
/// per forza quello del socket: il runtime di Functions può consumare lui
/// X-Forwarded-For e mettere lì l'indirizzo di chi ha chiamato l'host. Con Core
/// Tools, in locale, succede sempre, e l'header non arriva a questo codice.
/// </summary>
public sealed class ClientIpResolver(IOptions<DemoOptions> options)
{
    private const string ForwardedForHeader = "X-Forwarded-For";

    public ClientAddress Resolve(HttpContext httpContext)
    {
        var forwarded = FromTheRight(
            httpContext.Request.Headers[ForwardedForHeader], options.Value.TrustedProxyCount);

        // TryParse toglie la porta, anche da un IPv6 tra parentesi quadre. Se il valore
        // scelto non è un indirizzo vale la connessione, mai un altro valore dell'header.
        return ClientAddress.From(IPEndPoint.TryParse(forwarded, out var endpoint)
            ? endpoint.Address
            : httpContext.Connection.RemoteIpAddress);
    }

    /// <summary>
    /// Il valore di X-Forwarded-For nella posizione indicata contando da destra (1 è
    /// l'ultimo), o il primo se i valori sono meno. Più righe dell'header valgono come
    /// un'unica lista, nell'ordine in cui arrivano; gli elementi vuoti non contano.
    /// Vuoto se non ci sono valori o se la posizione è 0, cioè senza proxy. Parte dal
    /// fondo e si ferma al valore cercato: l'inizio dell'header, lungo quanto vuole chi
    /// chiama, non viene nemmeno letto.
    /// </summary>
    private static ReadOnlySpan<char> FromTheRight(StringValues lines, int position)
    {
        ReadOnlySpan<char> chosen = default;
        for (var line = lines.Count - 1; line >= 0 && position > 0; line--)
        {
            var rest = lines[line].AsSpan();
            while (position > 0 && !rest.IsEmpty)
            {
                var comma = rest.LastIndexOf(',');
                var value = rest[(comma + 1)..].Trim();
                rest = comma < 0 ? default : rest[..comma];
                if (!value.IsEmpty)
                {
                    chosen = value;
                    position--;
                }
            }
        }

        return chosen;
    }
}
