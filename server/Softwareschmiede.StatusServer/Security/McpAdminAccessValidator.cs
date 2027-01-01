using System.Security.Cryptography;
using System.Text;

namespace Softwareschmiede.StatusServer.Security;

/// <summary>Zugangskontrolle des maschinellen MCP-Update-Triggers (<c>/mcp</c>).
/// Der Trigger steuert den Code-Austausch und Neustart des internetexponierten Servers
/// und ist daher an eine administrative Berechtigung gebunden — nicht an die
/// Consumer-Relay-Tokens, die flächendeckend an App-Installationen auf
/// Anwender-Maschinen ausgegeben werden und ausschließlich dem Abruf von
/// Arbeitsaufträgen dienen. Da die interaktive Admin-Anmeldung (Cookie-Session)
/// maschinell nicht nutzbar ist, bildet ein dediziertes Admin-Maschinentoken in der
/// Server-Konfiguration (<c>McpAdmin:Token</c>) den maschinellen Admin-Zugang:
/// Es wird ausschließlich vom Betreiber an die Orchestrierungs-Automatisierung
/// vergeben, niemals an Consumer-Clients. Ohne Konfiguration ist der Trigger
/// fail-closed deaktiviert — kein Token der Welt erhält dann Zugang.</summary>
public sealed class McpAdminAccessValidator
{
    /// <summary>Konfigurationsschlüssel des dedizierten Admin-Maschinentokens.</summary>
    public const string ConfigurationKey = "McpAdmin:Token";

    /// <summary>Empfohlene Mindestlänge des Admin-Maschinentokens (Zeichen).</summary>
    public const int RecommendedMinTokenLength = 32;

    /// <summary>Schlüssel des HttpContext-Items, unter dem die Middleware den
    /// Fingerabdruck des authentifizierten Tokens für das Audit-Logging hinterlegt.</summary>
    public const string TokenFingerprintItemKey = "McpAdminTokenFingerprint";

    private readonly string? _configuredToken;

    /// <summary>Erstellt den Validator und protokolliert die Betriebsbereitschaft
    /// des Triggers (deaktiviert ohne Konfiguration, schwaches Token unter der
    /// empfohlenen Mindestlänge).</summary>
    /// <param name="configuration">Die Server-Konfiguration.</param>
    /// <param name="logger">Der Logger.</param>
    public McpAdminAccessValidator(IConfiguration configuration, ILogger<McpAdminAccessValidator> logger)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(logger);

        var configured = configuration[ConfigurationKey]?.Trim();
        _configuredToken = string.IsNullOrEmpty(configured) ? null : configured;
        if (_configuredToken is null)
        {
            logger.LogWarning(
                "MCP-Update-Trigger ist DEAKTIVIERT: {ConfigurationKey} ist nicht konfiguriert. " +
                "Der /mcp-Endpunkt lehnt sämtliche Anfragen ab, bis ein dediziertes Admin-Maschinentoken hinterlegt wird.",
                ConfigurationKey);
        }
        else if (_configuredToken.Length < RecommendedMinTokenLength)
        {
            logger.LogWarning(
                "Das konfigurierte Admin-Maschinentoken ({ConfigurationKey}) ist kürzer als die empfohlenen {MinLength} Zeichen — der Update-Trigger steuert den Code-Austausch des Servers und erfordert ein hochwertiges Secret.",
                ConfigurationKey,
                RecommendedMinTokenLength);
        }
    }

    /// <summary>Ob der Trigger konfiguriert und damit grundsätzlich erreichbar ist.</summary>
    public bool IsConfigured => _configuredToken is not null;

    /// <summary>Prüft ein vorgelegtes Bearer-Token konstantzeit gegen das konfigurierte
    /// Admin-Maschinentoken. Consumer-Relay-Tokens werden hier nicht akzeptiert —
    /// die Berechtigungen sind bewusst getrennt.</summary>
    /// <param name="presented">Das vorgelegte Token (oder <see langword="null"/>).</param>
    /// <returns><see langword="true"/> nur bei exakter Übereinstimmung mit dem Admin-Token.</returns>
    public bool IsValid(string? presented)
        => _configuredToken is not null
            && !string.IsNullOrEmpty(presented)
            && SecretComparer.FixedTimeEquals(presented, _configuredToken);

    /// <summary>Bildet den nicht reversiblen Audit-Fingerabdruck eines Tokens
    /// (erste 12 Hex-Zeichen des SHA-256). Bei hochwertigen Tokens ist der
    /// Fingerabdruck nicht rückrechenbar und erlaubt dennoch die forensische
    /// Zuordnung, welche Token-Generation einen Trigger-Aufruf ausgelöst hat.</summary>
    /// <param name="presented">Das authentifizierte Token.</param>
    /// <returns>Der zwölfstellige Hex-Fingerabdruck.</returns>
    public static string Fingerprint(string presented)
    {
        ArgumentException.ThrowIfNullOrEmpty(presented);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(presented)))[..12].ToLowerInvariant();
    }
}
