using System.Net;
using System.Text.Json;
using Ancorhash.Api.Http;
using Ancorhash.Api.Middleware;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Api;

/// <summary>
/// Il limite per IP della demo, dal middleware in giù come nell'host: il resolver
/// dell'indirizzo, i contatori e la risposta 429. Davanti all'app c'è un proxy, che
/// aggiunge in coda a X-Forwarded-For l'indirizzo del client con la sua porta.
/// </summary>
public sealed class RateLimitingMiddlewareTests
{
    private const string DemoNotarize = "/api/v1/demo/notarize";

    private readonly MemoryCache _counters = new(new MemoryCacheOptions());
    private readonly LogRecorder _logs = new();
    private readonly RateLimitingMiddleware _middleware;
    private int _functionRuns;

    public RateLimitingMiddlewareTests() => _middleware = new RateLimitingMiddleware(
        new FixedWindowRateLimiter(_counters, TimeProvider.System),
        TestClientIp.Resolver(),
        Options.Create(new DemoOptions()),
        Options.Create(new ForwardedHeadersOptions()),
        _logs.For<RateLimitingMiddleware>());

    [Fact]
    public async Task AMadeUpForwardedFor_DoesNotGetAroundTheLimit()
    {
        for (var request = 1; request <= 5; request++)
        {
            Assert.Equal(StatusCodes.Status200OK, (await InvokeAsync("203.0.113.7:1000")).StatusCode);
        }

        var sixth = await InvokeAsync("9.9.9.9, 203.0.113.7:1001");

        Assert.Equal(StatusCodes.Status429TooManyRequests, sixth.StatusCode);
        Assert.InRange(int.Parse(sixth.Headers.RetryAfter.ToString()), 1, 60);
        Assert.Equal("error", Body(sixth).GetProperty("status").GetString());
        Assert.Equal(
            "Too many requests from this address. Try again in a minute.",
            Body(sixth).GetProperty("detail").GetString());
        Assert.Equal(5, _functionRuns);
        // Nel log l'indirizzo vero del client, non quello che ha scritto lui.
        Assert.Contains("per IP 203.0.113.7 ", _logs.Text);
        // La diagnostica temporanea riporta X-Forwarded-For per intero: qui conta la riga del limite.
        Assert.DoesNotContain("9.9.9.9", Assert.Single(_logs.Entries, entry => entry.Contains("Rate limit superato")));
    }

    [Fact]
    public async Task ANewMadeUpValueOnEveryRequest_IsStillOneClient_WithOneCounter()
    {
        var statuses = new List<int>();
        for (var request = 1; request <= 8; request++)
        {
            statuses.Add((await InvokeAsync($"198.51.100.{request}, 203.0.113.7:{50000 + request}")).StatusCode);
        }

        Assert.Equal([200, 200, 200, 200, 200, 429, 429, 429], statuses);
        Assert.Equal(1, _counters.Count);
    }

    [Fact]
    public async Task EachClientHasItsOwnLimit()
    {
        for (var request = 1; request <= 5; request++)
        {
            await InvokeAsync("203.0.113.7:1000");
        }

        var sameClient = await InvokeAsync("203.0.113.7:1000");
        var anotherClient = await InvokeAsync("203.0.113.8:1000");

        Assert.Equal(StatusCodes.Status429TooManyRequests, sameClient.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, anotherClient.StatusCode);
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

    [Theory]
    [InlineData("/api/v1/demo/chains")]
    [InlineData("/api/v1/chains")]
    [InlineData("/api/v1/notarize")]
    public async Task TheOtherEndpoints_HaveNoLimitByIp(string path)
    {
        for (var request = 1; request <= 20; request++)
        {
            Assert.Equal(StatusCodes.Status200OK, (await InvokeAsync("203.0.113.7:1000", path)).StatusCode);
        }

        Assert.Equal(20, _functionRuns);
        Assert.Equal(0, _counters.Count);
    }

    /// <summary>Una richiesta attraverso il middleware; la Function, se ci arriva, risponde 200.</summary>
    private async Task<HttpResponse> InvokeAsync(string forwardedFor, string path = DemoNotarize)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.Path = path;
        httpContext.Request.Headers.Append("X-Forwarded-For", forwardedFor);
        // Chi si connette all'app è il proxy, per ogni client lo stesso.
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.5");
        httpContext.Response.Body = new MemoryStream();

        var context = new FakeFunctionContext(httpContext, TestContext.Current.CancellationToken);
        Assert.Same(httpContext, context.GetHttpContext());

        await _middleware.Invoke(context, _ =>
        {
            _functionRuns++;
            return Task.CompletedTask;
        });
        return httpContext.Response;
    }

    private static JsonElement Body(HttpResponse response) =>
        JsonDocument.Parse(((MemoryStream)response.Body).ToArray()).RootElement;
}
