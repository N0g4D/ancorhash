namespace Ancorhash.Core.Models;

/// <summary>
/// Comando di notarizzazione di un documento, ricevuto dal layer API.
/// Zero Data Leakage: il documento non transita mai dal backend, arriva solo il
/// suo digest già calcolato lato client.
/// </summary>
/// <param name="DocumentId">Identificativo del documento per il chiamante (es. dalla Power App).</param>
/// <param name="DocumentHash">
/// Digest di 32 byte: 64 caratteri esadecimali (con o senza 0x) oppure Base64.
/// </param>
/// <param name="ChainId">Chain ID EIP-155 della rete EVM di destinazione (es. 11155111).</param>
public sealed record NotarizationCommand(
    string DocumentId,
    string DocumentHash,
    int ChainId);

/// <summary>
/// Comando di notarizzazione di un run: più documenti sotto un solo record, la
/// radice dell'albero di Merkle dei loro digest.
/// </summary>
/// <param name="Items">
/// Da 1 a <see cref="Services.NotarizationService.MaxBatchSize"/> documenti. L'ordine
/// non conta e i duplicati sono ammessi: la radice dipende solo dall'insieme dei digest.
/// </param>
/// <param name="ChainId">Chain ID EIP-155 della rete EVM di destinazione.</param>
public sealed record BatchNotarizationCommand(
    IReadOnlyList<NotarizationItem> Items,
    int ChainId);

/// <summary>Un documento di un run: identificativo del chiamante e digest.</summary>
/// <param name="DocumentId">Identificativo del documento per il chiamante.</param>
/// <param name="DocumentHash">Digest di 32 byte, in esadecimale o Base64.</param>
public sealed record NotarizationItem(
    string DocumentId,
    string DocumentHash);
