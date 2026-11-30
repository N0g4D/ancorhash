using System.ComponentModel.DataAnnotations;

namespace Ancorhash.Infrastructure.Configuration;

/// <summary>
/// Chiavi API delle integrazioni (sezione "Api"). In configurazione ci sono solo gli
/// SHA-256 delle chiavi: in Azure il segreto Api--KeyHashes del Key Vault caricato da
/// KeyVault:Uri, in locale Api__KeyHashes in local.settings.json. Le chiavi restano a
/// chi le usa. Con ValidateOnStart l'app non parte senza almeno un hash valido (vedi
/// <see cref="ApiKeyOptionsValidator"/>).
/// </summary>
public sealed class ApiKeyOptions
{
    public const string SectionName = "Api";

    /// <summary>Chiave di configurazione degli hash, per i messaggi di errore.</summary>
    public const string KeyHashesConfigKey = "Api:KeyHashes";

    /// <summary>Lunghezza di uno SHA-256 in esadecimale.</summary>
    public const int KeyHashLength = 64;

    private static readonly char[] Separators = [',', ';', ' ', '\t', '\r', '\n'];

    /// <summary>
    /// SHA-256 delle chiavi ammesse, in esadecimale (64 caratteri), separati da
    /// virgole: un solo valore, perché un segreto del Key Vault è una stringa. Più
    /// hash permettono di ruotare una chiave senza interrompere i client.
    /// </summary>
    public string? KeyHashes { get; init; }

    /// <summary>
    /// Richieste al minuto ammesse per ogni chiave sugli endpoint di integrazione.
    /// Il contatore è in memoria, quindi vale per istanza: con più istanze il limite
    /// effettivo si moltiplica.
    /// </summary>
    [Range(1, 10_000)]
    public int RequestsPerMinutePerKey { get; init; } = 60;

    /// <summary>Gli hash configurati, così come sono scritti, senza separatori né voci vuote.</summary>
    public IReadOnlyList<string> GetKeyHashes() =>
        (KeyHashes ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries);
}
