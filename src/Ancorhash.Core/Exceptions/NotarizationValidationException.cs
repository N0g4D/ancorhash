namespace Ancorhash.Core.Exceptions;

/// <summary>
/// Richiesta di notarizzazione non valida (mappata su HTTP 400 dal layer API). Il
/// messaggio è in inglese perché arriva al client così com'è, nel detail della risposta.
/// </summary>
public sealed class NotarizationValidationException(string message) : Exception(message);
