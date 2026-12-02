using System.Text.Json;
using Ancorhash.Api.Functions;
using Ancorhash.Core.Services;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Ancorhash.Tests.TestVectors;

namespace Ancorhash.Tests.Api;

/// <summary>
/// Il limite sul body di una richiesta: 1 MB sugli endpoint delle integrazioni, 16 KB
/// sulla demo. Oltre, la risposta è 413: subito, se la richiesta dichiara la sua
/// lunghezza con Content-Length, altrimenti durante la lettura, che si ferma lì.
/// </summary>
public sealed class RequestBodyLimitTests
{
    private const int ChainId = FakeRegistryRelayer.ChainId;
    private const int IntegrationLimit = 1024 * 1024;
    private const int DemoLimit = 16 * 1024;

    private readonly FakeRegistryRelayer _relayer = new();
    private readonly FakeTurnstileValidator _turnstile = new();
    private readonly NotarizeFunction _api;
    private readonly DemoNotarizeFunction _demo;

    public RequestBodyLimitTests()
    {
        var options = Options.Create(new BlockchainOptions
        {
            RegistryAddress = FakeRegistryRelayer.Registry,
            Networks = { [ChainId] = new NetworkConfig { RpcUrl = "https://sepolia.example.org", IsTestnet = true } },
        });
        var service = new NotarizationService(_relayer, NullLogger<NotarizationService>.Instance);

        _api = new NotarizeFunction(service, TestApiKeys.Gate(), options, NullLogger<NotarizeFunction>.Instance);
        _demo = new DemoNotarizeFunction(
            service,
            _turnstile,
            TestClientIp.Resolver(),
            TestDemo.RateLimiter(),
            options,
            TestDemo.Options(),
            NullLogger<DemoNotarizeFunction>.Instance);
    }

    /// <summary>Gli endpoint che leggono un body.</summary>
    public enum Endpoint
    {
        Notarize,
        NotarizeBatch,
        DemoNotarize,
    }

    public static TheoryData<Endpoint> EachEndpoint() => [.. Enum.GetValues<Endpoint>()];

    public static TheoryData<Endpoint, bool> EachEndpoint_WithAndWithoutContentLength()
    {
        var cases = new TheoryData<Endpoint, bool>();
        foreach (var endpoint in Enum.GetValues<Endpoint>())
        {
            cases.Add(endpoint, true);
            cases.Add(endpoint, false);
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(EachEndpoint_WithAndWithoutContentLength))]
    public async Task ABodyOfExactlyTheLimit_IsAccepted(Endpoint endpoint, bool withContentLength)
    {
        var body = BodyOf(endpoint, LimitOf(endpoint));

        var (status, _) = await PostAsync(endpoint, body, withContentLength);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Single(_relayer.Calls);
    }

    [Theory]
    [MemberData(nameof(EachEndpoint_WithAndWithoutContentLength))]
    public async Task ABodyOneByteOverTheLimit_Returns413_BeforeTurnstileAndTheChain(Endpoint endpoint, bool withContentLength)
    {
        var limit = LimitOf(endpoint);
        var body = BodyOf(endpoint, limit + 1);

        var (status, response) = await PostAsync(endpoint, body, withContentLength);

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, status);
        Assert.Equal("error", response.GetProperty("status").GetString());
        Assert.Equal(
            $"The request body is too large: the limit is {limit} bytes.",
            response.GetProperty("detail").GetString());
        Assert.Empty(_turnstile.RemoteIps);
        Assert.Empty(_relayer.Calls);
    }

    [Theory]
    [MemberData(nameof(EachEndpoint))]
    public async Task WithContentLength_ABodyOverTheLimit_IsRefusedWithoutReadingAByte(Endpoint endpoint)
    {
        var body = BodyOf(endpoint, LimitOf(endpoint) + 1);

        var (status, _) = await PostAsync(endpoint, body, withContentLength: true);

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, status);
        Assert.Equal(0, body.Position);
    }

    [Theory]
    [MemberData(nameof(EachEndpoint))]
    public async Task WithoutContentLength_TheLimitHoldsWhileReading_AndTheReadingStopsThere(Endpoint endpoint)
    {
        // Otto volte il limite: senza un limite durante la lettura arriverebbe tutto in memoria.
        var limit = LimitOf(endpoint);
        var body = BodyOf(endpoint, limit * 8);

        var (status, _) = await PostAsync(endpoint, body, withContentLength: false);

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, status);
        // Letto il primo byte oltre il limite, più quello che stava nello stesso blocco di lettura.
        Assert.InRange(body.Position, limit + 1, limit * 2);
    }

    [Theory]
    [InlineData(Endpoint.Notarize, true)]
    [InlineData(Endpoint.Notarize, false)]
    [InlineData(Endpoint.NotarizeBatch, true)]
    [InlineData(Endpoint.NotarizeBatch, false)]
    public async Task WithoutAnApiKey_ABodyOverTheLimit_Is401_AndIsNotRead(Endpoint endpoint, bool withContentLength)
    {
        var body = BodyOf(endpoint, IntegrationLimit * 8);

        var (status, _) = await PostAsync(endpoint, body, withContentLength, withApiKey: false);

        Assert.Equal(StatusCodes.Status401Unauthorized, status);
        Assert.Equal(0, body.Position);
    }

    [Fact]
    public async Task ARunOfOneThousandItems_WithTheLongestIdentifiers_IsUnder400KB_AndIsAccepted()
    {
        var payload = new
        {
            items = Enumerable.Range(1, NotarizationService.MaxBatchSize).Select(i => new
            {
                document_id = $"{i:d4}".PadRight(NotarizationService.MaxDocumentIdLength, 'x'),
                document_hash = $"0x{i:x64}",
            }),
            chain_id = ChainId,
        };
        var body = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(payload));

        var (status, response) = await PostAsync(Endpoint.NotarizeBatch, body, withContentLength: true);

        Assert.InRange(body.Length, 300_000, 400_000);
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(NotarizationService.MaxBatchSize, response.GetProperty("receipts").GetArrayLength());
    }

    private static int LimitOf(Endpoint endpoint) =>
        endpoint == Endpoint.DemoNotarize ? DemoLimit : IntegrationLimit;

    /// <summary>
    /// Un body JSON valido per l'endpoint, portato alla lunghezza voluta con spazi in
    /// coda: per JSON non contano, per il limite sì.
    /// </summary>
    private static MemoryStream BodyOf(Endpoint endpoint, int length)
    {
        object payload = endpoint switch
        {
            Endpoint.Notarize => new { document_id = "a.pdf", document_hash = AncorhashHex, chain_id = ChainId },
            Endpoint.NotarizeBatch => new
            {
                items = new[] { new { document_id = "a.pdf", document_hash = AncorhashHex } },
                chain_id = ChainId,
            },
            _ => new
            {
                document_id = "demo",
                document_hash = AncorhashHex,
                chain_id = ChainId,
                turnstile_token = FakeTurnstileValidator.ValidToken,
            },
        };

        var body = new byte[length];
        body.AsSpan().Fill((byte)' ');
        JsonSerializer.SerializeToUtf8Bytes(payload).CopyTo(body, 0);
        return new MemoryStream(body);
    }

    private Task<FunctionResponse> PostAsync(
        Endpoint endpoint, MemoryStream body, bool withContentLength, bool withApiKey = true) =>
        FunctionHttp.PostStreamAsync(
            endpoint switch
            {
                Endpoint.Notarize => _api.RunAsync,
                Endpoint.NotarizeBatch => _api.RunBatchAsync,
                _ => _demo.RunAsync,
            },
            body,
            withContentLength ? body.Length : null,
            TestContext.Current.CancellationToken,
            "application/json",
            withApiKey && endpoint != Endpoint.DemoNotarize ? [TestApiKeys.Header] : []);
}
