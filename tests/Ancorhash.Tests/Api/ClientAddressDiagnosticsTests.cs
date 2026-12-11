using System.Net;
using Ancorhash.Api.Http;
using Ancorhash.Api.Middleware;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Ancorhash.Tests.Api;

/// <summary>
/// La diagnostica temporanea sull'indirizzo del client (branch diag/client-address).
/// Conta soprattutto la regola sui valori delle intestazioni: nel log va il valore
/// solo di quelle fatte di indirizzi IP, perché in ogni altra può esserci un segreto.
/// </summary>
public sealed class ClientAddressDiagnosticsTests
{
    private const string Secret = "s3cr3t-7c1e0b52d9";

    [Theory]
    [InlineData("203.0.113.7", "\"203.0.113.7\"")]
    [InlineData("203.0.113.7:51234", "\"203.0.113.7:51234\"")]
    [InlineData("2001:db8::1", "\"2001:db8::1\"")]
    [InlineData("[2001:db8::1]", "\"[2001:db8::1]\"")]
    [InlineData("[2001:db8::1]:51234", "\"[2001:db8::1]:51234\"")]
    [InlineData("::ffff:203.0.113.7", "\"::ffff:203.0.113.7\"")]
    [InlineData("9.9.9.9,203.0.113.7:1001 ,\t[::1]:80", "\"9.9.9.9, 203.0.113.7:1001, [::1]:80\"")]
    public void AValueMadeOfAddresses_IsWritten(string value, string written) =>
        Assert.Equal(written, ClientAddressDiagnostics.AddressesIn(value));

    [Theory]
    // Un numero solo, e le altre forme che IPAddress.TryParse accetta come IPv4.
    [InlineData("1234")]
    [InlineData("1.2")]
    [InlineData("0x7f.0.0.1")]
    [InlineData("010.0.0.1")]
    // Quasi un indirizzo.
    [InlineData("256.0.0.1")]
    [InlineData("203.0.113.7.1")]
    [InlineData("203.0.113.7:99999")]
    [InlineData("[2001:db8::1")]
    [InlineData("::1.2")]
    [InlineData("fe80::1%" + Secret)]
    // Un testo qualunque.
    [InlineData("Bearer " + Secret)]
    [InlineData("")]
    // Una lista mista, e una con un elemento vuoto.
    [InlineData("203.0.113.7, " + Secret)]
    [InlineData("203.0.113.7,")]
    public void AnyOtherValue_IsNotWritten(string value) =>
        Assert.Null(ClientAddressDiagnostics.AddressesIn(value));

    [Fact]
    public void EveryLineOfAHeader_MustBeMadeOfAddresses()
    {
        Assert.Equal(
            "\"203.0.113.7\" \"10.0.0.5:443, ::1\"",
            ClientAddressDiagnostics.AddressesIn(new StringValues(["203.0.113.7", "10.0.0.5:443, ::1"])));
        Assert.Null(ClientAddressDiagnostics.AddressesIn(new StringValues(["203.0.113.7", Secret])));
        Assert.Null(ClientAddressDiagnostics.AddressesIn(StringValues.Empty));
    }

    [Fact]
    public void OfEveryHeaderTheName_AndTheValueOnlyOfTheOnesMadeOfAddresses()
    {
        var headers = new HeaderDictionary
        {
            ["X-Forwarded-For"] = "9.9.9.9, 203.0.113.7:1001",
            ["Authorization"] = "Bearer " + Secret,
            ["x-api-key"] = Secret,
            ["Cookie"] = "session=" + Secret,
            ["CLIENT-IP"] = "203.0.113.7:51234",
            ["X-Client-Port"] = "51234",
        };

        Assert.Equal(
            "intestazioni=[Authorization, CLIENT-IP, Cookie, x-api-key, X-Client-Port, X-Forwarded-For]; "
            + "indirizzi=[CLIENT-IP=\"203.0.113.7:51234\", X-Forwarded-For=\"9.9.9.9, 203.0.113.7:1001\"]",
            ClientAddressDiagnostics.DescribeHeaders(headers));
    }

    [Fact]
    public void TheHeadersTheHostSaw_AreReadFromTheBindingData_WithTheSameRule()
    {
        var bindingData = new Dictionary<string, object?>
        {
            ["Headers"] = $$"""
                {"X-Forwarded-For":"203.0.113.7:51234","x-functions-key":"{{Secret}}","Accept":["*/*"],"X-Original-For":["127.0.0.1:40123","[::1]:40124"],"Content-Length":0}
                """,
        };

        Assert.Equal(
            "intestazioni=[Accept, Content-Length, X-Forwarded-For, x-functions-key, X-Original-For]; "
            + "indirizzi=[X-Forwarded-For=\"203.0.113.7:51234\", X-Original-For=\"127.0.0.1:40123\" \"[::1]:40124\"]",
            ClientAddressDiagnostics.DescribeHost(bindingData));
    }

    [Fact]
    public void WithoutHeadersItCanRead_TheHostLineSaysOnlyThat()
    {
        Assert.Equal(
            "\"Headers\" non c'è nei binding data",
            ClientAddressDiagnostics.DescribeHost(new Dictionary<string, object?> { ["Query"] = "{}" }));
        Assert.Equal(
            "\"Headers\" non c'è in una forma che si legge (tipo System.String)",
            ClientAddressDiagnostics.DescribeHost(new Dictionary<string, object?> { ["Headers"] = "Bearer " + Secret }));
        Assert.Equal(
            "\"Headers\" non c'è in una forma che si legge (tipo System.String)",
            ClientAddressDiagnostics.DescribeHost(new Dictionary<string, object?> { ["Headers"] = $"[\"{Secret}\"]" }));
        Assert.Equal(
            "\"Headers\" non c'è in una forma che si legge (tipo null)",
            ClientAddressDiagnostics.DescribeHost(new Dictionary<string, object?> { ["Headers"] = null }));
    }

    [Fact]
    public async Task TheMiddleware_WritesTheTwoLines_WithNoSecret_AndTheRequestGoesOn()
    {
        var logs = new LogRecorder();
        var middleware = Middleware(logs, Options.Create(new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.All }));
        var httpContext = DemoRequest();
        var bindingData = new Dictionary<string, object?>
        {
            ["Headers"] = $$"""{"Authorization":"Bearer {{Secret}}","CLIENT-IP":"203.0.113.7:51234","Host":"api.example"}""",
        };

        var functionRan = false;
        await middleware.Invoke(
            new FakeFunctionContext(httpContext, TestContext.Current.CancellationToken, bindingData),
            _ =>
            {
                functionRan = true;
                return Task.CompletedTask;
            });

        Assert.True(functionRan);
        Assert.Equal(StatusCodes.Status200OK, httpContext.Response.StatusCode);
        Assert.Collection(
            logs.Entries,
            worker => Assert.StartsWith(
                "Warning: DIAG client-address worker Connection.RemoteIpAddress=10.0.0.5; Connection.RemotePort=40123; "
                + "ClientIpResolver=203.0.113.7; Demo:TrustedProxyCount=1; "
                + "intestazioni=[Authorization, Cookie, X-Api-Key, X-Forwarded-For]; "
                + "indirizzi=[X-Forwarded-For=\"9.9.9.9, 203.0.113.7:1001\"]; "
                + "ForwardedHeaders=All (15); ForwardLimit=1; ForwardedForHeaderName=X-Forwarded-For; "
                + "OriginalForHeaderName=X-Original-For; KnownProxies=[::1]; KnownIPNetworks=[127.0.0.0/8] | ",
                worker),
            host => Assert.StartsWith(
                "Warning: DIAG client-address host intestazioni=[Authorization, CLIENT-IP, Host]; "
                + "indirizzi=[CLIENT-IP=\"203.0.113.7:51234\"] | ",
                host));
        Assert.DoesNotContain(Secret, logs.Text);
    }

    [Fact]
    public async Task ADiagnosticThatFails_SaysOnlyTheTypeOfTheException_AndChangesNothing()
    {
        var logs = new LogRecorder();
        var middleware = Middleware(logs, new OptionsThatThrow());

        // Senza binding data FakeFunctionContext lancia anche per la riga dell'host.
        var statuses = new List<int>();
        for (var request = 1; request <= 6; request++)
        {
            var httpContext = DemoRequest();
            await middleware.Invoke(
                new FakeFunctionContext(httpContext, TestContext.Current.CancellationToken),
                _ => Task.CompletedTask);
            statuses.Add(httpContext.Response.StatusCode);
        }

        Assert.Equal([200, 200, 200, 200, 200, 429], statuses);
        Assert.Equal(
            6,
            logs.Entries.Count(entry => entry.StartsWith(
                "Warning: DIAG client-address failed worker System.InvalidOperationException | ", StringComparison.Ordinal)));
        Assert.Equal(
            6,
            logs.Entries.Count(entry => entry.StartsWith(
                "Warning: DIAG client-address failed host System.NotSupportedException | ", StringComparison.Ordinal)));
        Assert.DoesNotContain(Secret, logs.Text);
    }

    private static RateLimitingMiddleware Middleware(LogRecorder logs, IOptions<ForwardedHeadersOptions> forwarded) => new(
        new FixedWindowRateLimiter(new MemoryCache(new MemoryCacheOptions()), TimeProvider.System),
        TestClientIp.Resolver(),
        Options.Create(new DemoOptions()),
        forwarded,
        logs.For<RateLimitingMiddleware>());

    /// <summary>Una richiesta alla demo con un segreto in tre intestazioni.</summary>
    private static DefaultHttpContext DemoRequest()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.Path = "/api/v1/demo/notarize";
        httpContext.Request.Headers.Append("X-Forwarded-For", "9.9.9.9, 203.0.113.7:1001");
        httpContext.Request.Headers.Append("Authorization", "Bearer " + Secret);
        httpContext.Request.Headers.Append("X-Api-Key", Secret);
        httpContext.Request.Headers.Append("Cookie", "session=" + Secret);
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.5");
        httpContext.Connection.RemotePort = 40123;
        httpContext.Response.Body = new MemoryStream();
        return httpContext;
    }

    private sealed class OptionsThatThrow : IOptions<ForwardedHeadersOptions>
    {
        public ForwardedHeadersOptions Value => throw new InvalidOperationException("Bearer " + Secret);
    }
}
