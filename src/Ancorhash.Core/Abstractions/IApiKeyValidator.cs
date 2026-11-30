using System.Diagnostics.CodeAnalysis;

namespace Ancorhash.Core.Abstractions;

/// <summary>
/// Autenticazione dei client delle API di integrazione (bot, flussi RPA, agent)
/// con una chiave API. Il backend conosce solo gli hash delle chiavi, mai le chiavi.
/// </summary>
public interface IApiKeyValidator
{
    /// <summary>
    /// Verifica una chiave presentata dal client.
    /// </summary>
    /// <param name="apiKey">La chiave così come arriva nella richiesta.</param>
    /// <param name="keyId">
    /// Identificativo della chiave riconosciuta, ricavato dal suo hash: è l'unica
    /// cosa che può finire nei log e nelle chiavi del rate limit, mai la chiave.
    /// </param>
    /// <returns>True solo se la chiave corrisponde a uno degli hash configurati.</returns>
    bool TryValidate(string? apiKey, [NotNullWhen(true)] out string? keyId);
}
