using System.Net;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Ancorhash.Api.Http;

/// <summary>
/// L'indirizzo di chi chiama. L'API non si fida di nessuna intestazione, a meno che
/// il deployment non le dica quale scrive la piattaforma che le sta davanti
/// (Demo:ClientAddressHeader): ogni altra la può scrivere chi chiama, e
/// inventandone una a ogni richiesta aggirerebbe il limite per IP della demo.
/// Senza quel nome vale l'indirizzo della connessione, qualunque intestazione porti
/// la richiesta. Con il nome vale il valore di quell'intestazione, ma solo se ha una
/// riga sola con un valore solo, e quel valore è un indirizzo; in ogni altro caso
/// vale l'indirizzo della connessione, mai un altro valore.
/// X-Forwarded-For qui non serve a niente: l'host di Functions la riscrive con
/// l'indirizzo di chi si è connesso a lui, e il worker la consuma prima di questo
/// codice. Su Flex Consumption chi si connette all'host è un componente locale della
/// piattaforma, quindi la connessione è 127.0.0.1 per tutti, e l'indirizzo di chi
/// chiama sta in CLIENT-IP, che la piattaforma scrive al posto di qualunque cosa
/// mandi chi chiama (verificato l'11 dicembre 2026).
/// </summary>
public sealed class ClientIpResolver(IOptions<DemoOptions> options)
{
    /// <summary>Il nome dell'intestazione configurata; vuoto se non ce n'è una.</summary>
    public string HeaderName => options.Value.ClientAddressHeader ?? string.Empty;

    public ClientAddress Resolve(HttpContext httpContext) => Resolve(httpContext, out _);

    /// <param name="httpContext">La richiesta.</param>
    /// <param name="headerGaveNoAddress">
    /// True quando un'intestazione è configurata e la richiesta non ne ha ricavato un
    /// indirizzo: l'indirizzo restituito è allora quello della connessione.
    /// </param>
    public ClientAddress Resolve(HttpContext httpContext, out bool headerGaveNoAddress)
    {
        headerGaveNoAddress = false;
        if (HeaderName.Length > 0)
        {
            // Il nome non distingue maiuscole e minuscole, ed è solo quello: con
            // CLIENT-IP, un'intestazione CLIENT_IP non viene letta. TryParse toglie la
            // porta, anche da un IPv6 tra parentesi quadre, e rifiuta una lista.
            var lines = httpContext.Request.Headers[HeaderName];
            if (lines.Count == 1 && IPEndPoint.TryParse(lines[0].AsSpan(), out var endpoint))
            {
                return ClientAddress.From(endpoint.Address);
            }

            headerGaveNoAddress = true;
        }

        return ClientAddress.From(httpContext.Connection.RemoteIpAddress);
    }
}
