using System.Globalization;

namespace Ancorhash.Api.Contracts;

/// <summary>
/// Il formato delle ricevute, uno solo per un output solo e per un output di un
/// run: la versione, descritta in docs/receipts.md, e la forma di orari, hash e
/// link. tools/verify_receipt.py legge questo formato, e lo definisce.
/// </summary>
internal static class ReceiptFormat
{
    /// <summary>Versione del formato delle ricevute, nel campo "version".</summary>
    public const int Version = 1;

    /// <summary>Orario ISO 8601 in UTC, al secondo come l'orario di un blocco. Null se non c'è ancora.</summary>
    public static string? Timestamp(DateTimeOffset? anchoredAt) =>
        anchoredAt?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Link alla transazione sul block explorer, se la rete ne ha uno e c'è una transazione.</summary>
    public static string? TransactionUrl(string? explorerBaseUrl, string? transactionHash) =>
        string.IsNullOrWhiteSpace(explorerBaseUrl) || transactionHash is null
            ? null
            : $"{explorerBaseUrl.TrimEnd('/')}/tx/{transactionHash}";

    /// <summary>Un hash nella forma canonica dei digest: esadecimale minuscolo con prefisso 0x.</summary>
    public static string Hex(ReadOnlyMemory<byte> hash) => "0x" + Convert.ToHexStringLower(hash.Span);
}
