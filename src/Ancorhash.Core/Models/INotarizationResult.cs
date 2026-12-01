namespace Ancorhash.Core.Models;

/// <summary>
/// Quello che ogni esito di notarizzazione dice, di un solo digest o di un run:
/// dove verificarlo (rete, registry e anchorer) e se la conferma manca ancora.
/// </summary>
public interface INotarizationResult
{
    /// <summary>Chain ID EIP-155 della rete.</summary>
    int ChainId { get; }

    /// <summary>Indirizzo di AncorhashRegistry su quella rete.</summary>
    string RegistryAddress { get; }

    /// <summary>Indirizzo a cui sono intestati i record.</summary>
    string AnchorerAddress { get; }

    /// <summary>True se una transazione attende ancora la conferma.</summary>
    bool IsPending { get; }
}
