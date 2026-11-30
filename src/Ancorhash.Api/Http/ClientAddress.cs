using System.Net;
using System.Net.Sockets;

namespace Ancorhash.Api.Http;

/// <summary>
/// L'indirizzo del client di una richiesta, nelle due forme che servono: completo,
/// per i log e per Turnstile, e come partizione su cui il rate limit per IP conta le
/// richieste. Lo ricava <see cref="ClientIpResolver"/>.
/// </summary>
public sealed class ClientAddress
{
    private const string Unknown = "unknown";

    // Un prefisso /64: i primi 8 dei 16 byte di un IPv6.
    private const int Ipv6PrefixBytes = 8;

    private ClientAddress(string? address, string partition)
    {
        Address = address;
        Partition = partition;
    }

    /// <summary>
    /// L'indirizzo completo, senza porta: è quello da dare a Turnstile. Null se
    /// nemmeno la connessione ne ha uno.
    /// </summary>
    public string? Address { get; }

    /// <summary>
    /// Ciò su cui il rate limit conta le richieste del client. Un IPv4 conta per sé.
    /// Un IPv6 conta per il suo prefisso /64: a un solo utente ne viene assegnato uno
    /// intero, e contando per indirizzo gli basterebbe cambiarlo a ogni richiesta.
    /// </summary>
    public string Partition { get; }

    /// <summary>L'indirizzo completo, per i log: "unknown" se manca.</summary>
    public override string ToString() => Address ?? Unknown;

    /// <summary>
    /// Un IPv4 mappato in IPv6 (::ffff:a.b.c.d) vale come quell'IPv4, sia come
    /// indirizzo sia come partizione: è lo stesso client, e i mappati stanno tutti in
    /// un solo /64.
    /// </summary>
    public static ClientAddress From(IPAddress? address)
    {
        if (address is null)
        {
            return new ClientAddress(null, Unknown);
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var text = address.ToString();
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return new ClientAddress(text, text);
        }

        Span<byte> prefix = stackalloc byte[16];
        address.TryWriteBytes(prefix, out _);
        prefix[Ipv6PrefixBytes..].Clear();
        return new ClientAddress(text, $"{new IPAddress(prefix)}/{Ipv6PrefixBytes * 8}");
    }
}
