using System.Net;
using Ancorhash.Api.Http;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;

namespace Ancorhash.Tests.Api;

/// <summary>
/// L'indirizzo di chi chiama: quello della connessione, a meno che il deployment
/// non dica in quale intestazione lo scrive la piattaforma (Demo:ClientAddressHeader).
/// Di quell'intestazione vale una riga sola con un indirizzo solo; ogni altra la può
/// scrivere chi chiama, e non viene letta.
/// </summary>
public sealed class ClientIpResolverTests
{
    // Chi si è connesso all'app: non chi chiama, e su Flex Consumption lo stesso per tutti.
    private const string Connection = "10.0.0.5";
    private const string Header = TestClientIp.PlatformHeader;

    [Fact]
    public void WithoutAConfiguredHeader_TheClientIsTheConnection_WhateverTheRequestCarries()
    {
        var client = Resolve(
            configured: null,
            out var headerGaveNoAddress,
            ("X-Forwarded-For", "9.9.9.9, 203.0.113.7:51234"),
            ("CLIENT-IP", "203.0.113.7:51234"),
            ("X-Real-IP", "203.0.113.7"));

        Assert.Equal(Connection, client.Address);
        Assert.Equal(Connection, client.ToString());
        Assert.Equal(Connection, client.Partition);
        Assert.False(headerGaveNoAddress);
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7", "203.0.113.7")]
    [InlineData("203.0.113.7:51234", "203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8::7", "2001:db8::7", "2001:db8::/64")]
    [InlineData("2001:DB8:0:0:0:0:0:7", "2001:db8::7", "2001:db8::/64")]
    [InlineData("[2001:db8::7]", "2001:db8::7", "2001:db8::/64")]
    [InlineData("[2001:db8::7]:51234", "2001:db8::7", "2001:db8::/64")]
    // Un IPv4 mappato in IPv6 vale come quell'IPv4.
    [InlineData("::ffff:203.0.113.7", "203.0.113.7", "203.0.113.7")]
    [InlineData("[::ffff:203.0.113.7]:51234", "203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:cb00:7107", "203.0.113.7", "203.0.113.7")]
    public void WithTheHeader_TheClientIsItsValue_WithoutItsPortAndItsBrackets(
        string value, string address, string partition)
    {
        // Le altre intestazioni le scrive chi chiama, e non contano.
        var client = Resolve(Header, out var headerGaveNoAddress, (Header, value), ("X-Forwarded-For", "9.9.9.9"));

        Assert.Equal(address, client.Address);
        Assert.Equal(address, client.ToString());
        Assert.Equal(partition, client.Partition);
        Assert.False(headerGaveNoAddress);
    }

    [Theory]
    [InlineData("CLIENT-IP", "Client-Ip")]
    [InlineData("client-ip", "CLIENT-IP")]
    [InlineData("Client-IP", "client-ip")]
    public void TheNameOfTheHeader_IsNotCaseSensitive(string configured, string sent)
    {
        var client = Resolve(configured, out var headerGaveNoAddress, (sent, "203.0.113.7:51234"));

        Assert.Equal("203.0.113.7", client.Address);
        Assert.False(headerGaveNoAddress);
    }

    [Fact]
    public void WithoutTheHeaderInTheRequest_TheClientIsTheConnection()
    {
        var client = Resolve(Header, out var headerGaveNoAddress, ("X-Forwarded-For", "203.0.113.7:51234"));

        Assert.Equal(Connection, client.Address);
        Assert.True(headerGaveNoAddress);
    }

    [Theory]
    [InlineData("203.0.113.7", "198.51.100.4")]
    // Nemmeno due righe uguali: la piattaforma ne scrive una.
    [InlineData("203.0.113.7", "203.0.113.7")]
    public void TwoLinesOfTheHeader_GiveTheConnection_NeverOneOfThem(string first, string second)
    {
        var client = Resolve(Header, out var headerGaveNoAddress, (Header, first), (Header, second));

        Assert.Equal(Connection, client.Address);
        Assert.True(headerGaveNoAddress);
    }

    [Theory]
    // Una lista.
    [InlineData("203.0.113.7, 198.51.100.4")]
    [InlineData("203.0.113.7,198.51.100.4")]
    [InlineData("9.9.9.9, 203.0.113.7:51234")]
    [InlineData("203.0.113.7,")]
    // Una lista dopo una zona: per IPEndPoint.TryParse la zona di un IPv6 è tutto ciò
    // che segue il %, virgole e spazi compresi, e il valore sarebbe il primo indirizzo.
    [InlineData("::ffff:203.0.113.9%x, 79.168.198.224:53477")]
    [InlineData("2001:db8::dead%x, 79.168.198.224:53477")]
    [InlineData("2001:db8::dead%, 79.168.198.224:53477")]
    [InlineData("[2001:db8::dead%x, 79.168.198.224]:53477")]
    // Un indirizzo con una zona: chi chiama da Internet non ne ha una.
    [InlineData("fe80::1%1")]
    [InlineData("2001:db8::dead%x")]
    // Un carattere che un indirizzo non ha, dove TryParse leggerebbe 127.0.0.1.
    [InlineData("0x7f.0.0.1")]
    // Un testo che non è un indirizzo.
    [InlineData("unknown")]
    [InlineData("not-an-address")]
    [InlineData("example.org:443")]
    [InlineData("999.0.113.7")]
    [InlineData("203.0.113.7:port")]
    [InlineData("203.0.113.7:70000")]
    [InlineData("for=203.0.113.7")]
    // Vuota.
    [InlineData("")]
    [InlineData("   ")]
    public void AValueThatIsNotOneAddress_GivesTheConnection_NeverAPartOfIt(string value)
    {
        var client = Resolve(Header, out var headerGaveNoAddress, (Header, value));

        Assert.Equal(Connection, client.Address);
        Assert.Equal(Connection, client.Partition);
        Assert.True(headerGaveNoAddress);
    }

    [Fact]
    public void AHeaderWithAnotherName_IsNotRead_HoweverCloseTheName()
    {
        // Con il trattino basso è un'altra intestazione, e la scrive chi chiama.
        var client = Resolve(
            Header,
            out var headerGaveNoAddress,
            ("CLIENT_IP", "203.0.113.7"),
            ("X-Client-IP", "203.0.113.7"),
            ("X-Azure-ClientIP", "203.0.113.7"),
            ("True-Client-IP", "203.0.113.7"));

        Assert.Equal(Connection, client.Address);
        Assert.True(headerGaveNoAddress);
    }

    [Fact]
    public void TwoAddressesOfTheSame64_AreOnePartition_AndKeepTheirFullAddress()
    {
        var first = FromHeader("[2001:db8:1:2::a]:51234");
        var second = FromHeader("2001:db8:1:2:ffff:ffff:ffff:b");
        var anotherPrefix = FromHeader("2001:db8:1:3::a");

        Assert.Equal("2001:db8:1:2::/64", first.Partition);
        Assert.Equal(first.Partition, second.Partition);
        Assert.NotEqual(first.Partition, anotherPrefix.Partition);
        Assert.Equal("2001:db8:1:2::a", first.Address);
        Assert.Equal("2001:db8:1:2:ffff:ffff:ffff:b", second.Address);
    }

    [Fact]
    public void AnIpv4MappedInIpv6_CountsAsThatIpv4_NotAsItsPrefix()
    {
        var mapped = FromHeader("::ffff:203.0.113.7");

        Assert.Equal(FromHeader("203.0.113.7").Partition, mapped.Partition);
        // Tutti i mappati stanno in un solo /64: un altro IPv4 resta un'altra partizione.
        Assert.NotEqual(mapped.Partition, FromHeader("::ffff:203.0.113.8").Partition);
    }

    [Theory]
    [InlineData("::ffff:10.0.0.5", "10.0.0.5", "10.0.0.5")]
    [InlineData("2001:db8:9:9::5", "2001:db8:9:9::5", "2001:db8:9:9::/64")]
    public void TheAddressOfTheConnection_IsTreatedTheSameWay(string connection, string address, string partition)
    {
        var client = Resolve(configured: null, IPAddress.Parse(connection), out _);

        Assert.Equal(address, client.Address);
        Assert.Equal(partition, client.Partition);
    }

    [Fact]
    public void WithoutAnyAddress_TheClientIsUnknown()
    {
        var client = Resolve(Header, connection: null, out var headerGaveNoAddress, (Header, "not-an-address"));

        Assert.Null(client.Address);
        Assert.Equal("unknown", client.ToString());
        Assert.Equal("unknown", client.Partition);
        Assert.True(headerGaveNoAddress);
    }

    /// <summary>L'indirizzo con l'intestazione configurata e quel solo valore nella richiesta.</summary>
    private static ClientAddress FromHeader(string value) => Resolve(Header, out _, (Header, value));

    private static ClientAddress Resolve(
        string? configured, out bool headerGaveNoAddress, params (string Name, string Value)[] headers) =>
        Resolve(configured, IPAddress.Parse(Connection), out headerGaveNoAddress, headers);

    /// <param name="configured">Demo:ClientAddressHeader; null se non è impostata.</param>
    /// <param name="connection">L'indirizzo di chi si è connesso all'app.</param>
    /// <param name="headerGaveNoAddress">Ciò che il resolver dice dell'intestazione configurata.</param>
    /// <param name="headers">Le intestazioni della richiesta; lo stesso nome più volte dà più righe.</param>
    private static ClientAddress Resolve(
        string? configured,
        IPAddress? connection,
        out bool headerGaveNoAddress,
        params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = connection;
        foreach (var (name, value) in headers)
        {
            context.Request.Headers.Append(name, value);
        }

        return TestClientIp.Resolver(configured).Resolve(context, out headerGaveNoAddress);
    }
}
