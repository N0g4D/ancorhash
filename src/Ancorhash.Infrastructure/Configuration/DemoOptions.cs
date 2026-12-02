using System.ComponentModel.DataAnnotations;

namespace Ancorhash.Infrastructure.Configuration;

/// <summary>
/// Impostazioni della demo pubblica (sezione "Demo"). Con ValidateOnStart l'app non
/// parte se un valore è fuori dai limiti.
/// </summary>
public sealed class DemoOptions
{
    public const string SectionName = "Demo";

    /// <summary>
    /// Numero di proxy davanti all'app (variabile d'ambiente Demo__TrustedProxyCount),
    /// ognuno dei quali aggiunge in coda a X-Forwarded-For l'indirizzo di chi si è
    /// connesso a lui. Da qui si ricava l'indirizzo del client, su cui la demo conta il
    /// limite per IP: è il valore in questa posizione contando da destra, cioè l'ultimo
    /// con un proxy e il penultimo con due. I valori più a sinistra li scrive chi
    /// chiama e non contano. Con 0 l'header è ignorato e vale l'indirizzo della
    /// connessione, che vale anche quando l'header non arriva all'app perché lo ha
    /// già consumato il runtime di Functions. Dopo il deploy il risultato va
    /// verificato, come spiega il README.
    /// </summary>
    [Range(0, 5, ErrorMessage = "Demo:TrustedProxyCount deve essere tra 0 e 5: è il numero di proxy davanti all'app.")]
    public int TrustedProxyCount { get; init; } = 1;

    /// <summary>
    /// Tetto della demo per tutta la giornata (variabile d'ambiente
    /// Demo__MaxRequestsPerDay): quante richieste a /api/v1/demo/notarize possono
    /// superare Turnstile in una finestra di 24 ore, contate insieme da qualunque
    /// indirizzo arrivino. Il limite per IP ferma un indirizzo solo: questo protegge i
    /// fondi del relayer da molti indirizzi insieme. Oltre il tetto la risposta è 429
    /// con Retry-After. Il contatore è in memoria come gli altri, quindi riparte da
    /// zero quando l'istanza viene riciclata.
    /// </summary>
    [Range(1, 100_000, ErrorMessage = "Demo:MaxRequestsPerDay deve essere tra 1 e 100000: è il tetto di richieste della demo in 24 ore.")]
    public int MaxRequestsPerDay { get; init; } = 500;
}
