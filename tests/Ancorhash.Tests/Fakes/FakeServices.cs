using Ancorhash.Core.Abstractions;

namespace Ancorhash.Tests.Fakes;

/// <summary>Turnstile finto: accetta solo <see cref="ValidToken"/>.</summary>
internal sealed class FakeTurnstileValidator : ITurnstileValidator
{
    public const string ValidToken = "turnstile-ok";

    /// <summary>L'indirizzo del client ricevuto a ogni verifica (null se non era noto).</summary>
    public List<string?> RemoteIps { get; } = [];

    /// <summary>Se valorizzata, ogni verifica la lancia: un errore che il validatore vero non prevede.</summary>
    public Exception? Failure { get; set; }

    public Task<bool> ValidateAsync(string token, string? remoteIp, CancellationToken cancellationToken = default)
    {
        RemoteIps.Add(remoteIp);
        return Failure is null ? Task.FromResult(token == ValidToken) : Task.FromException<bool>(Failure);
    }
}

/// <summary>Oracolo prezzi finto con un prezzo fisso (null = non disponibile).</summary>
internal sealed class FixedPriceOracle(decimal? usdPrice) : IPriceOracleService
{
    public Task<decimal?> GetUsdPriceAsync(string coinId, CancellationToken cancellationToken = default) =>
        Task.FromResult(usdPrice);
}
