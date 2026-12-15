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
    /// Un nome di intestazione HTTP, cioè un token: lettere, cifre e pochi segni,
    /// senza spazi, virgole né due punti.
    /// </summary>
    private const string HeaderNamePattern = @"^[!#$%&'*+\-.^_`|~0-9A-Za-z]+$";

    /// <summary>
    /// Il nome dell'intestazione in cui la piattaforma davanti all'API scrive
    /// l'indirizzo di chi chiama, e che chi chiama non può scrivere (variabile
    /// d'ambiente Demo__ClientAddressHeader). Su quell'indirizzo la demo conta il
    /// limite per IP, e lo ricevono Turnstile e i log. Vuota, come è se manca, l'API
    /// non legge nessuna intestazione e vale l'indirizzo della connessione. Con un
    /// nome, dell'intestazione vale un valore solo che sia un indirizzo IP, con o
    /// senza porta: un indirizzo con una zona non vale. Su Azure Functions Flex
    /// Consumption è CLIENT-IP: lì la connessione è la stessa per tutti. Dopo ogni
    /// deploy il risultato va verificato, come spiega il README.
    /// </summary>
    [RegularExpression(
        HeaderNamePattern,
        ErrorMessage = "Demo:ClientAddressHeader deve essere vuota o il nome di un'intestazione HTTP, senza spazi, virgole né due punti: è l'intestazione in cui la piattaforma scrive l'indirizzo di chi chiama.")]
    public string ClientAddressHeader { get; init; } = string.Empty;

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
