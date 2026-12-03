namespace Ancorhash.Core.Exceptions;

/// <summary>
/// Il chain_id richiesto non è presente nella configurazione dei network
/// supportati (mappata su HTTP 400 dal layer API). Il messaggio è in inglese perché
/// arriva al client così com'è, nel detail della risposta.
/// </summary>
public sealed class UnsupportedChainException(int chainId)
    : Exception($"The EVM network with chain_id {chainId} is not supported.")
{
    public int ChainId { get; } = chainId;
}
