using System.Net;
using System.Text.Json;
using Ancorhash.Api.Http;
using Ancorhash.Api.Middleware;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Caching.Memory;

namespace Ancorhash.Tests.Api;

/// <summary>
/// Il limite per IP della demo, dal middleware in giù come nell'host: il resolver
/// dell'indirizzo, i contatori e la risposta 429. La connessione è la stessa per
/// tutti, come su Flex Consumption, e l'indirizzo di chi chiama lo scrive la
/// piattaforma nell'intestazione configurata, con la sua porta.
/// </summary>
public sealed class RateLimitingMiddlewareTests
{
    private const string DemoNotarize = "/api/v1/demo/notarize";
    private const string Header = TestClientIp.PlatformHeader;
    private const string Connection = "10.0.0.5";
    private const string Secret = "ahk_5e1f0c27b6a94d03";

    private readonly MemoryCache _counters = new(new MemoryCacheOptions());
    private readonly LogRecorder _logs = new();
    private readonly RateLimitingMiddleware _middleware;
    private int _functionRuns;

    public RateLimitingMiddlewareTests() => _middleware = Middleware(Header);

    [Fact]
    public async Task TheSixthRequestOfAnAddressInAMinute_Is429_AndTheLogHasThatAddress()
    {
        for (var request = 1; request <= 5; request++)
        {
            Assert.Equal(StatusCodes.Status200OK, (await InvokeAsync("203.0.113.7:1000")).StatusCode);
        }

        var sixth = await InvokeAsync("203.0.113.7:1001");

        Assert.Equal(StatusCodes.Status429TooManyRequests, sixth.StatusCode);
        Assert.InRange(int.Parse(sixth.Headers.RetryAfter.ToString()), 1, 60);
        Assert.Equal("error", Body(sixth).GetProperty("status").GetString());
        Assert.Equal(
            "Too many requests from this address. Try again in a minute.",
            Body(sixth).GetProperty("detail").GetString());
        Assert.Equal(5, _functionRuns);
        // L'intestazione ha dato l'indirizzo: nel log c'è solo la riga del limite.
        Assert.Contains("per IP 203.0.113.7 ", Assert.Single(_logs.Entries));
    }

    [Fact]
    public async Task TheSameAddress_WithOtherMadeUpHeadersOnEveryRequest_IsOneClient_WithOneCounter()
    {
        var statuses = new List<int>();
        for (var request = 1; request <= 8; request++)
        {
            var madeUp = $"198.51.100.{request}";
            var response = await InvokeAsync(
                $"203.0.113.7:{50000 + request}",
                DemoNotarize,
                ("X-Forwarded-For", madeUp),
                ("CLIENT_IP", madeUp),
                ("X-Client-IP", madeUp),
                ("X-Real-IP", madeUp));
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([200, 200, 200, 200, 200, 429, 429, 429], statuses);
        Assert.Equal(1, _counters.Count);
        Assert.DoesNotContain("198.51.100.", _logs.Text);
    }

    [Fact]
    public async Task TwoAddressesInTheHeader_HaveTheirOwnCounters()
    {
        for (var request = 1; request <= 5; request++)
        {
            await InvokeAsync("203.0.113.7:1000");
        }

        var sameAddress = await InvokeAsync("203.0.113.7:1000");
        var anotherAddress = await InvokeAsync("203.0.113.8:1000");

        Assert.Equal(StatusCodes.Status429TooManyRequests, sameAddress.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, anotherAddress.StatusCode);
        Assert.Equal(2, _counters.Count);
    }

    [Fact]
    public async Task Ipv6AddressesOfTheSame64_ShareTheLimit_AndTheLogHasTheFullAddress()
    {
        for (var request = 1; request <= 5; request++)
        {
            Assert.Equal(
                StatusCodes.Status200OK,
                (await InvokeAsync($"[2001:db8:1:2::{request:x}]:51234")).StatusCode);
        }

        var sameNetwork = await InvokeAsync("[2001:db8:1:2:aaaa:bbbb:cccc:dddd]:51234");
        var anotherNetwork = await InvokeAsync("[2001:db8:1:3::1]:51234");

        Assert.Equal(StatusCodes.Status429TooManyRequests, sameNetwork.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, anotherNetwork.StatusCode);
        Assert.Contains("per IP 2001:db8:1:2:aaaa:bbbb:cccc:dddd ", _logs.Text);
    }

    [Fact]
    public async Task WhenTheHeaderGivesNoAddress_OneWarningPerRequestNamesIt_NeverItsValue_AndTheConnectionCounts()
    {
        // Un segreto al posto dell'indirizzo: nel log va il nome dell'intestazione, mai il valore.
        var withASecret = await InvokeAsync(Secret);

        Assert.Equal(StatusCodes.Status200OK, withASecret.StatusCode);
        Assert.Equal(
            $"Warning: Demo:ClientAddressHeader: l'intestazione {Header} manca o non è un indirizzo solo, "
            + $"quindi vale l'indirizzo della connessione, {Connection}",
            Assert.Single(_logs.Entries).Split(" | ")[0]);
        Assert.DoesNotContain(Secret, _logs.Text);

        // Senza l'intestazione, e con una lista: una riga per richiesta, e tutti sullo
        // stesso contatore, quello della connessione.
        var statuses = new List<int>();
        for (var request = 2; request <= 6; request++)
        {
            var response = request % 2 == 0
                ? await InvokeAsync(clientIp: null)
                : await InvokeAsync($"203.0.113.{request}, {Secret}");
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([200, 200, 200, 200, 429], statuses);
        Assert.Equal(1, _counters.Count);
        Assert.Equal(6, _logs.Entries.Count(entry => entry.StartsWith(
            "Warning: Demo:ClientAddressHeader:", StringComparison.Ordinal)));
        Assert.Contains($"per IP {Connection} ", Assert.Single(_logs.Entries, entry => entry.Contains("Rate limit superato")));
        Assert.DoesNotContain(Secret, _logs.Text);
        Assert.DoesNotContain("203.0.113.", _logs.Text);
    }

    [Fact]
    public async Task AListAfterAZone_WithAnotherFirstAddressOnEveryRequest_IsTheConnection_WithOneCounter_AndAWarningPerRequest()
    {
        // Per IPEndPoint.TryParse la zona di un IPv6 è tutto ciò che segue il %: questa
        // lista sarebbe il suo primo indirizzo. Su una piattaforma che aggiungesse il suo
        // valore in coda a quello di chi chiama, chi chiama ne sceglierebbe uno a ogni
        // richiesta, e avrebbe un contatore nuovo ogni volta.
        var statuses = new List<int>();
        for (var request = 1; request <= 6; request++)
        {
            var response = await InvokeAsync($"::ffff:203.0.113.{request}%x, 198.51.100.7:1234");
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([200, 200, 200, 200, 200, 429], statuses);
        Assert.Equal(1, _counters.Count);
        Assert.Equal(6, _logs.Entries.Count(entry => entry.StartsWith(
            "Warning: Demo:ClientAddressHeader:", StringComparison.Ordinal)));
        Assert.Contains($"per IP {Connection} ", Assert.Single(_logs.Entries, entry => entry.Contains("Rate limit superato")));
        // Del valore nel log non c'è niente: né il primo indirizzo, né il secondo, né la zona.
        Assert.DoesNotContain("203.0.113.", _logs.Text);
        Assert.DoesNotContain("198.51.100.", _logs.Text);
        Assert.DoesNotContain("%x", _logs.Text);
    }

    [Fact]
    public async Task WithoutAConfiguredHeader_TheConnectionCounts_WhateverTheRequestCarries_AndNoWarningIsWritten()
    {
        var middleware = Middleware(clientAddressHeader: null);
        var statuses = new List<int>();
        for (var request = 1; request <= 6; request++)
        {
            var madeUp = $"203.0.113.{request}";
            var response = await InvokeAsync(madeUp, DemoNotarize, middleware, ("X-Forwarded-For", madeUp));
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([200, 200, 200, 200, 200, 429], statuses);
        Assert.Contains($"per IP {Connection} ", Assert.Single(_logs.Entries));
        Assert.DoesNotContain("203.0.113.", _logs.Text);
    }

    [Theory]
    [InlineData("/api/v1/demo/chains")]
    [InlineData("/api/v1/chains")]
    [InlineData("/api/v1/notarize")]
    public async Task TheOtherEndpoints_HaveNoLimitByIp_AndNoWarning(string path)
    {
        for (var request = 1; request <= 20; request++)
        {
            Assert.Equal(StatusCodes.Status200OK, (await InvokeAsync(clientIp: null, path)).StatusCode);
        }

        Assert.Equal(20, _functionRuns);
        Assert.Equal(0, _counters.Count);
        Assert.Empty(_logs.Entries);
    }

    private RateLimitingMiddleware Middleware(string? clientAddressHeader) => new(
        new FixedWindowRateLimiter(_counters, TimeProvider.System),
        TestClientIp.Resolver(clientAddressHeader),
        _logs.For<RateLimitingMiddleware>());

    private Task<HttpResponse> InvokeAsync(
        string? clientIp, string path = DemoNotarize, params (string Name, string Value)[] otherHeaders) =>
        InvokeAsync(clientIp, path, _middleware, otherHeaders);

    /// <summary>Una richiesta attraverso il middleware; la Function, se ci arriva, risponde 200.</summary>
    /// <param name="clientIp">Il valore dell'intestazione della piattaforma; null se la richiesta non ce l'ha.</param>
    /// <param name="path">Il percorso della richiesta.</param>
    /// <param name="middleware">Il middleware da attraversare.</param>
    /// <param name="otherHeaders">Le intestazioni che scrive chi chiama.</param>
    private async Task<HttpResponse> InvokeAsync(
        string? clientIp,
        string path,
        RateLimitingMiddleware middleware,
        params (string Name, string Value)[] otherHeaders)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.Path = path;
        if (clientIp is not null)
        {
            httpContext.Request.Headers.Append(Header, clientIp);
        }

        foreach (var (name, value) in otherHeaders)
        {
            httpContext.Request.Headers.Append(name, value);
        }

        // Chi si connette all'app è la piattaforma, per ogni client la stessa.
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse(Connection);
        httpContext.Response.Body = new MemoryStream();

        var context = new FakeFunctionContext(httpContext, TestContext.Current.CancellationToken);
        Assert.Same(httpContext, context.GetHttpContext());

        await middleware.Invoke(context, _ =>
        {
            _functionRuns++;
            return Task.CompletedTask;
        });
        return httpContext.Response;
    }

    private static JsonElement Body(HttpResponse response) =>
        JsonDocument.Parse(((MemoryStream)response.Body).ToArray()).RootElement;
}
