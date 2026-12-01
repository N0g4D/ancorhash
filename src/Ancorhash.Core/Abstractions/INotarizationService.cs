using Ancorhash.Core.Models;

namespace Ancorhash.Core.Abstractions;

/// <summary>
/// Caso d'uso di notarizzazione: valida i comandi e delega l'ancoraggio al relayer.
/// Ogni record è la radice di un albero di Merkle (RFC 9162, SHA-256), anche per un
/// documento solo: il digest di un client non viene mai ancorato così com'è.
/// Idempotente: un documento già notarizzato è un successo con l'orario originale.
/// </summary>
public interface INotarizationService
{
    /// <summary>
    /// Notarizza un singolo documento come un run di uno: il record è la radice
    /// dell'albero che ha il suo digest per unica foglia,
    /// <c>SHA-256(0x00 || digest)</c>. È lo stesso record di un run che contiene
    /// solo quel digest.
    /// </summary>
    /// <exception cref="Exceptions.NotarizationValidationException">Comando non valido.</exception>
    /// <exception cref="Exceptions.UnsupportedChainException">Chain id non configurato.</exception>
    /// <exception cref="Exceptions.BlockchainUnavailableException">Nodo RPC non raggiungibile.</exception>
    /// <exception cref="Exceptions.BlockchainTransactionException">Transazione rifiutata dopo i retry, o revertita.</exception>
    Task<NotarizationResult> NotarizeAsync(
        NotarizationCommand command,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Notarizza un run di documenti con un solo record: la radice dell'albero di
    /// Merkle dei loro digest (RFC 9162, SHA-256). Le foglie sono i digest distinti
    /// in ordine crescente di byte, quindi la radice dipende solo dall'insieme dei
    /// documenti: lo stesso run in un altro ordine, o con dei duplicati, dà la stessa
    /// radice e le stesse prove, e non genera un'altra transazione. I singoli digest
    /// non vengono ancorati.
    /// </summary>
    /// <exception cref="Exceptions.NotarizationValidationException">Comando non valido.</exception>
    /// <exception cref="Exceptions.UnsupportedChainException">Chain id non configurato.</exception>
    /// <exception cref="Exceptions.BlockchainUnavailableException">Nodo RPC non raggiungibile.</exception>
    /// <exception cref="Exceptions.BlockchainTransactionException">Transazione rifiutata dopo i retry, o revertita.</exception>
    Task<NotarizationResult> NotarizeBatchAsync(
        BatchNotarizationCommand command,
        CancellationToken cancellationToken = default);
}
