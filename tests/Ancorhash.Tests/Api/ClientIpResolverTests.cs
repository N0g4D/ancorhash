using System.Net;
using Ancorhash.Api.Http;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;

namespace Ancorhash.Tests.Api;

/// <summary>
/// L'indirizzo del client da X-Forwarded-For, contando da destra tanti valori quanti
/// sono i proxy davanti all'app: i valori più a sinistra li scrive chi chiama.
/// </summary>
public sealed class ClientIpResolverTests
{
    // Chi si è connesso all'app: l'ultimo proxy, non il client.
    private const string Connection = "10.0.0.5";

    [Fact]
    public void WithOneProxy_TheClientIsTheLastValue_WithoutItsPort()
    {
        var client = Resolve(1, "1.2.3.4, 203.0.113.7:51234");

        Assert.Equal("203.0.113.7", client.Address);
        Assert.Equal("203.0.113.7", client.ToString());
        Assert.Equal("203.0.113.7", client.Partition);
    }

    [Fact]
    public void OneProxyIsTheDefault()
    {
        var client = Resolve(trustedProxyCount: null, "1.2.3.4, 203.0.113.7:51234");

        Assert.Equal("203.0.113.7", client.Address);
    }

    [Fact]
    public void SeveralHeaderLines_AreOneList_InTheOrderTheyArrive()
    {
        string[] lines = ["1.2.3.4, 198.51.100.4", "203.0.113.7:51234"];

        Assert.Equal("203.0.113.7", Resolve(1, lines).Address);
        Assert.Equal("198.51.100.4", Resolve(2, lines).Address);
        Assert.Equal("1.2.3.4", Resolve(3, lines).Address);
        // Le stesse righe nell'ordine opposto: l'ultimo valore è un altro.
        Assert.Equal("198.51.100.4", Resolve(1, lines[1], lines[0]).Address);
    }

    [Theory]
    [InlineData("[2001:db8::7]:51234")]
    [InlineData("1.2.3.4, [2001:db8::7]:51234")]
    [InlineData("[2001:db8::7]")]
    [InlineData("2001:db8::7")]
    [InlineData("2001:DB8:0:0:0:0:0:7")]
    public void AnIpv6_LosesItsPortAndItsBrackets(string forwardedFor)
    {
        var client = Resolve(1, forwardedFor);

        Assert.Equal("2001:db8::7", client.Address);
        Assert.Equal("2001:db8::/64", client.Partition);
    }

    [Fact]
    public void WithoutTheHeader_TheClientIsTheConnection()
    {
        var client = Resolve(1);

        Assert.Equal(Connection, client.Address);
        Assert.Equal(Connection, client.Partition);
    }

    [Theory]
    [InlineData("1.2.3.4, 203.0.113.7:51234, 10.0.0.1")]
    [InlineData("203.0.113.7, 10.0.0.1:443")]
    // Un solo valore, meno dei proxy: vale il primo.
    [InlineData("203.0.113.7")]
    public void WithTwoProxies_TheClientIsTheSecondValueFromTheRight_OrTheFirstWhenThereAreFewer(string forwardedFor)
    {
        Assert.Equal("203.0.113.7", Resolve(2, forwardedFor).Address);
    }

    [Theory]
    [InlineData("1.2.3.4, unknown")]
    [InlineData("1.2.3.4, not-an-address")]
    [InlineData("1.2.3.4, example.org:443")]
    [InlineData("1.2.3.4, 999.0.113.7")]
    [InlineData("1.2.3.4, 203.0.113.7:port")]
    [InlineData("1.2.3.4, 203.0.113.7:70000")]
    public void AValueThatIsNotAnAddress_GivesTheConnection_NeverAnotherValueOfTheHeader(string forwardedFor)
    {
        Assert.Equal(Connection, Resolve(1, forwardedFor).Address);
    }

    [Theory]
    [InlineData("203.0.113.7")]
    [InlineData("1.2.3.4, 203.0.113.7:51234")]
    public void WithNoProxy_TheHeaderIsIgnored(string forwardedFor)
    {
        Assert.Equal(Connection, Resolve(0, forwardedFor).Address);
    }

    [Theory]
    [InlineData(" 1.2.3.4 ,, 203.0.113.7:51234 , ", "203.0.113.7")]
    [InlineData("1.2.3.4,203.0.113.7", "203.0.113.7")]
    [InlineData(",", Connection)]
    [InlineData("   ", Connection)]
    [InlineData("", Connection)]
    public void SpacesAndEmptyElements_DoNotCount(string forwardedFor, string expected)
    {
        Assert.Equal(expected, Resolve(1, forwardedFor).Address);
    }

    [Fact]
    public void TwoAddressesOfTheSame64_AreOnePartition_AndKeepTheirFullAddress()
    {
        var first = Resolve(1, "[2001:db8:1:2::a]:51234");
        var second = Resolve(1, "2001:db8:1:2:ffff:ffff:ffff:b");
        var anotherPrefix = Resolve(1, "2001:db8:1:3::a");

        Assert.Equal("2001:db8:1:2::/64", first.Partition);
        Assert.Equal(first.Partition, second.Partition);
        Assert.NotEqual(first.Partition, anotherPrefix.Partition);
        Assert.Equal("2001:db8:1:2::a", first.Address);
        Assert.Equal("2001:db8:1:2:ffff:ffff:ffff:b", second.Address);
    }

    [Theory]
    [InlineData("::ffff:203.0.113.7")]
    [InlineData("[::ffff:203.0.113.7]:51234")]
    [InlineData("::ffff:cb00:7107")]
    public void AnIpv4MappedInIpv6_CountsAsThatIpv4_NotAsItsPrefix(string forwardedFor)
    {
        var mapped = Resolve(1, forwardedFor);

        Assert.Equal("203.0.113.7", mapped.Address);
        Assert.Equal(Resolve(1, "203.0.113.7").Partition, mapped.Partition);
        // Tutti i mappati stanno in un solo /64: un altro IPv4 resta un'altra partizione.
        Assert.NotEqual(mapped.Partition, Resolve(1, "::ffff:203.0.113.8").Partition);
    }

    [Theory]
    [InlineData("::ffff:10.0.0.5", "10.0.0.5", "10.0.0.5")]
    [InlineData("2001:db8:9:9::5", "2001:db8:9:9::5", "2001:db8:9:9::/64")]
    public void TheAddressOfTheConnection_IsTreatedTheSameWay(string connection, string address, string partition)
    {
        var client = Resolve(1, connection: IPAddress.Parse(connection));

        Assert.Equal(address, client.Address);
        Assert.Equal(partition, client.Partition);
    }

    [Fact]
    public void WithoutAnyAddress_TheClientIsUnknown()
    {
        var client = Resolve(1, connection: null, "not-an-address");

        Assert.Null(client.Address);
        Assert.Equal("unknown", client.ToString());
        Assert.Equal("unknown", client.Partition);
    }

    private static ClientAddress Resolve(int? trustedProxyCount, params string[] forwardedForLines) =>
        Resolve(trustedProxyCount, IPAddress.Parse(Connection), forwardedForLines);

    private static ClientAddress Resolve(int? trustedProxyCount, IPAddress? connection, params string[] forwardedForLines)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = connection;
        foreach (var line in forwardedForLines)
        {
            context.Request.Headers.Append("X-Forwarded-For", line);
        }

        return TestClientIp.Resolver(trustedProxyCount).Resolve(context);
    }
}
