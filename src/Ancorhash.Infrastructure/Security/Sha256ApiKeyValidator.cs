using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Ancorhash.Core.Abstractions;
using Ancorhash.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace Ancorhash.Infrastructure.Security;

/// <summary>
/// Verifica delle chiavi API contro gli SHA-256 configurati in Api:KeyHashes: calcola
/// lo SHA-256 della chiave presentata (UTF-8) e lo confronta in tempo costante con
/// ogni hash. La chiave non viene mai conservata né registrata nei log.
/// </summary>
public sealed class Sha256ApiKeyValidator : IApiKeyValidator
{
    /// <summary>Caratteri esadecimali dell'hash che formano l'identificativo della chiave.</summary>
    public const int KeyIdLength = 8;

    private readonly IReadOnlyList<KnownKey> _keys;

    public Sha256ApiKeyValidator(IOptions<ApiKeyOptions> options)
    {
        // Gli hash sono già validati all'avvio; i duplicati non servono.
        _keys = options.Value.GetKeyHashes()
            .Select(hash => hash.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Select(hash => new KnownKey(Convert.FromHexString(hash), hash[..KeyIdLength]))
            .ToList();
    }

    public bool TryValidate(string? apiKey, [NotNullWhen(true)] out string? keyId)
    {
        keyId = null;
        if (string.IsNullOrEmpty(apiKey))
        {
            return false;
        }

        Span<byte> presented = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(apiKey), presented);

        // Nessuna uscita anticipata: il tempo non dipende da quale hash corrisponde,
        // né da quanti byte iniziali ha in comune con quello presentato.
        foreach (var key in _keys)
        {
            if (CryptographicOperations.FixedTimeEquals(presented, key.Hash))
            {
                keyId = key.Id;
            }
        }

        return keyId is not null;
    }

    /// <param name="Hash">SHA-256 della chiave.</param>
    /// <param name="Id">Primi caratteri dell'hash in esadecimale: identificano la chiave nei log.</param>
    private sealed record KnownKey(byte[] Hash, string Id);
}
