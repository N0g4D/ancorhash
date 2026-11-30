using System.Buffers;
using Microsoft.Extensions.Options;

namespace Ancorhash.Infrastructure.Configuration;

/// <summary>
/// Validazione all'avvio degli hash delle chiavi API: almeno uno, e ognuno uno
/// SHA-256 in esadecimale. I messaggi indicano la posizione della voce sbagliata e
/// mai il suo valore: chi incolla per errore una chiave al posto del suo hash non
/// deve ritrovarla nei log dell'avvio.
/// </summary>
public sealed class ApiKeyOptionsValidator : IValidateOptions<ApiKeyOptions>
{
    private const string Key = ApiKeyOptions.KeyHashesConfigKey;

    private static readonly SearchValues<char> HexDigits =
        SearchValues.Create("0123456789abcdefABCDEF");

    public ValidateOptionsResult Validate(string? name, ApiKeyOptions options)
    {
        var hashes = options.GetKeyHashes();
        if (hashes.Count == 0)
        {
            return ValidateOptionsResult.Fail(
                $"{Key} è vuota: serve lo SHA-256 di almeno una chiave API (segreto Api--KeyHashes nel Key Vault, oppure Api__KeyHashes in local.settings.json). Più hash vanno in un solo valore, separati da virgole. Il README spiega come generare chiave e hash.");
        }

        var failures = hashes
            .Select((hash, index) => (Hash: hash, Position: index + 1))
            .Where(entry => !IsSha256Hex(entry.Hash))
            .Select(entry =>
                $"{Key}: la voce {entry.Position} non è uno SHA-256 in esadecimale (64 caratteri). Va configurato l'hash della chiave, non la chiave.")
            .ToList();

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    internal static bool IsSha256Hex(string value) =>
        value.Length == ApiKeyOptions.KeyHashLength && !value.AsSpan().ContainsAnyExcept(HexDigits);
}
