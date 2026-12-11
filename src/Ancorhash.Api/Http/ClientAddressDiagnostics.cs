using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ancorhash.Api.Http;

/// <summary>
/// DIAGNOSTICA TEMPORANEA del branch diag/client-address, che non va unito a main.
/// Descrive, per il log, da dove una richiesta dice di arrivare: la connessione, le
/// intestazioni come le vede il worker e come le ha viste l'host, e le
/// ForwardedHeadersOptions in vigore.
/// Di un'intestazione scrive sempre il nome. Il valore lo scrive solo se è fatto di
/// indirizzi IP (<see cref="AddressesIn"/>), e nessun nome fa eccezione: chi chiama può
/// mettere una chiave o un token in qualunque intestazione, e questa regola è l'unica
/// cosa che li tiene fuori dal log. Nel testo entra solo ciò che la regola ha letto
/// come indirizzo, mai il valore così com'è arrivato.
/// </summary>
public static class ClientAddressDiagnostics
{
    /// <summary>La chiave dei binding data con le intestazioni come le ha viste l'host.</summary>
    public const string HostHeadersKey = "Headers";

    // La forma più lunga di un IPv6: otto gruppi, gli ultimi due scritti come IPv4.
    private const int MaxIpv6Length = 45;

    private static readonly SearchValues<char> Ipv6Characters = SearchValues.Create("0123456789abcdefABCDEF:.");

    // I caratteri di un nome di intestazione (un token HTTP), più i due punti.
    private static readonly SearchValues<char> NameCharacters = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789!#$%&'*+-.^_`|~:");

    /// <summary>Il testo della riga del worker, dopo il prefisso.</summary>
    public static string DescribeWorker(
        HttpContext httpContext,
        ClientAddress resolved,
        int trustedProxyCount,
        ForwardedHeadersOptions forwarded)
    {
        var connection = httpContext.Connection;
        return string.Join(
            "; ",
            $"Connection.RemoteIpAddress={connection.RemoteIpAddress?.ToString() ?? "null"}",
            $"Connection.RemotePort={connection.RemotePort}",
            $"ClientIpResolver={resolved}",
            $"Demo:TrustedProxyCount={trustedProxyCount}",
            DescribeHeaders(httpContext.Request.Headers),
            $"ForwardedHeaders={forwarded.ForwardedHeaders} ({(int)forwarded.ForwardedHeaders})",
            $"ForwardLimit={forwarded.ForwardLimit?.ToString() ?? "null"}",
            $"ForwardedForHeaderName={forwarded.ForwardedForHeaderName}",
            $"OriginalForHeaderName={forwarded.OriginalForHeaderName}",
            $"KnownProxies=[{string.Join(", ", forwarded.KnownProxies)}]",
            $"KnownIPNetworks=[{string.Join(", ", forwarded.KnownIPNetworks)}]");
    }

    /// <summary>
    /// Il testo della riga dell'host, dopo il prefisso: le intestazioni che l'host ha
    /// messo nei binding data prima di passare la richiesta al worker, come oggetto
    /// JSON. Se la chiave non c'è, o non è un oggetto JSON, dice solo quello: del
    /// contenuto che non sa leggere non scrive niente, a parte il tipo .NET.
    /// </summary>
    public static string DescribeHost(IReadOnlyDictionary<string, object?> bindingData)
    {
        if (!bindingData.TryGetValue(HostHeadersKey, out var value))
        {
            return $"\"{HostHeadersKey}\" non c'è nei binding data";
        }

        return value is string json && TryReadJsonObject(json, out var headers)
            ? DescribeHeaders(headers)
            : $"\"{HostHeadersKey}\" non c'è in una forma che si legge (tipo {value?.GetType().FullName ?? "null"})";
    }

    /// <summary>
    /// I nomi di tutte le intestazioni, in ordine alfabetico, e poi nome e valore di
    /// quelle fatte di indirizzi.
    /// </summary>
    public static string DescribeHeaders(IEnumerable<KeyValuePair<string, StringValues>> headers)
    {
        var sorted = headers
            .Select(header => (Name: SafeName(header.Key), Addresses: AddressesIn(header.Value)))
            .OrderBy(header => header.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var names = string.Join(", ", sorted.Select(header => header.Name));
        var addresses = string.Join(
            ", ",
            sorted.Where(header => header.Addresses is not null).Select(header => $"{header.Name}={header.Addresses}"));
        return $"intestazioni=[{names}]; indirizzi=[{addresses}]";
    }

    /// <summary>
    /// Il valore di un'intestazione come va scritto nel log, o null se non va scritto.
    /// Va scritto solo se ogni elemento di ogni sua riga, separato da virgole e senza
    /// spazi intorno, è un indirizzo (<see cref="IsAddress"/>): basta un elemento che non
    /// lo è, anche vuoto, e dell'intestazione resta solo il nome. Ogni riga è tra
    /// virgolette, con gli elementi separati da virgola e spazio.
    /// </summary>
    public static string? AddressesIn(StringValues lines)
    {
        if (lines.Count == 0)
        {
            return null;
        }

        var written = new List<string>(lines.Count);
        foreach (var line in lines)
        {
            if (line is null)
            {
                return null;
            }

            var elements = line.Split(',');
            for (var index = 0; index < elements.Length; index++)
            {
                elements[index] = elements[index].Trim(' ', '\t');
                if (!IsAddress(elements[index]))
                {
                    return null;
                }
            }

            written.Add($"\"{string.Join(", ", elements)}\"");
        }

        return string.Join(' ', written);
    }

    /// <summary>
    /// True solo per un indirizzo IP con o senza porta: un IPv4 scritto con i quattro
    /// numeri decimali e i punti (a.b.c.d, a.b.c.d:porta), o un IPv6, anche tra
    /// parentesi quadre ([indirizzo], [indirizzo]:porta). IPAddress.TryParse da solo
    /// non basta: accetta anche "1234", "1.2", "0x7f.0.0.1" e un identificatore di zona
    /// con dentro del testo ("fe80::1%qualunque").
    /// </summary>
    public static bool IsAddress(ReadOnlySpan<char> element)
    {
        if (element.IsEmpty)
        {
            return false;
        }

        if (element[0] == '[')
        {
            var close = element.IndexOf(']');
            if (close < 0 || !IsIpv6(element[1..close]))
            {
                return false;
            }

            var afterBracket = element[(close + 1)..];
            return afterBracket.IsEmpty || (afterBracket[0] == ':' && IsPort(afterBracket[1..]));
        }

        var colon = element.IndexOf(':');
        if (colon < 0)
        {
            return IsIpv4(element);
        }

        // Con un solo ':' è un IPv4 con la porta; un IPv6 ne ha almeno due.
        return element.LastIndexOf(':') == colon
            ? IsIpv4(element[..colon]) && IsPort(element[(colon + 1)..])
            : IsIpv6(element);
    }

    private static bool IsIpv4(ReadOnlySpan<char> text)
    {
        for (var parts = 1; ; parts++)
        {
            var dot = text.IndexOf('.');
            if (!IsDecimal(dot < 0 ? text : text[..dot], maxDigits: 3, max: 255))
            {
                return false;
            }

            if (dot < 0)
            {
                return parts == 4;
            }

            if (parts == 4)
            {
                return false;
            }

            text = text[(dot + 1)..];
        }
    }

    private static bool IsPort(ReadOnlySpan<char> text) => IsDecimal(text, maxDigits: 5, max: 65535);

    /// <summary>Un numero decimale senza zeri davanti, che altrove si leggono come ottale.</summary>
    private static bool IsDecimal(ReadOnlySpan<char> text, int maxDigits, int max)
    {
        if (text.IsEmpty || text.Length > maxDigits || (text.Length > 1 && text[0] == '0'))
        {
            return false;
        }

        var value = 0;
        foreach (var character in text)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }

            value = (value * 10) + (character - '0');
        }

        return value <= max;
    }

    /// <summary>
    /// Un IPv6 senza parentesi né zona: solo cifre esadecimali, due punti e, per la
    /// coda scritta come IPv4, punti. La coda deve essere un IPv4 con i quattro numeri.
    /// </summary>
    private static bool IsIpv6(ReadOnlySpan<char> text)
    {
        if (text.Length > MaxIpv6Length || text.ContainsAnyExcept(Ipv6Characters))
        {
            return false;
        }

        var lastColon = text.LastIndexOf(':');
        if (lastColon < 0)
        {
            return false;
        }

        var dot = text.IndexOf('.');
        if (dot >= 0 && (dot < lastColon || !IsIpv4(text[(lastColon + 1)..])))
        {
            return false;
        }

        return IPAddress.TryParse(text, out var address) && address.AddressFamily == AddressFamily.InterNetworkV6;
    }

    /// <summary>Un carattere che non può stare in un nome di intestazione diventa '?'.</summary>
    private static string SafeName(string name) => string.Create(name.Length, name, static (safe, source) =>
    {
        for (var index = 0; index < source.Length; index++)
        {
            safe[index] = NameCharacters.Contains(source[index]) ? source[index] : '?';
        }
    });

    /// <summary>
    /// Le intestazioni da un oggetto JSON che ha per proprietà i loro nomi. Il valore è
    /// una stringa, o una lista di stringhe, una per riga; di ogni altra forma resta
    /// solo il nome.
    /// </summary>
    private static bool TryReadJsonObject(string json, out List<KeyValuePair<string, StringValues>> headers)
    {
        headers = [];
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                headers.Add(KeyValuePair.Create(property.Name, Lines(property.Value)));
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static StringValues Lines(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => new StringValues(value.GetString()),
        JsonValueKind.Array when value.EnumerateArray().All(line => line.ValueKind == JsonValueKind.String) =>
            new StringValues(value.EnumerateArray().Select(line => line.GetString()).ToArray()),
        _ => StringValues.Empty,
    };
}
