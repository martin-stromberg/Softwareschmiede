using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Zentrale geheimnisredigierende Textbehandlung der Orchestrierung. Dynamische
/// Bearer-Token und API-Keys werden exakt ersetzt; zusätzlich werden typische Secret-Felder
/// in JSON-/Konfigurations-/Schlüssel=Wert-Texten maskiert. Die Methode ist bewusst rein
/// geheimnisfrei und wirft bei leerem Eingabetext keine Ausnahme.</summary>
public static partial class OrchestrationSecretRedactor
{
    private static readonly ConcurrentDictionary<string, int> RegisteredSecrets = new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, byte> ProcessLifetimeSecrets = new(StringComparer.Ordinal);

    /// <summary>Erzeugt eine leere, besitzende Registrierung dynamischer Secretwerte. Mehrere
    /// Sessions können denselben Wert (z. B. einen API-Key) gleichzeitig registrieren; interne
    /// Referenzzählung stellt sicher, dass er erst nach der letzten Beendigung entfernt wird.</summary>
    public static SecretRegistrationScope CreateScope() => new();

    /// <summary>Registriert einen Secretwert für die gesamte Prozesslebensdauer — für
    /// dauerhaft hinterlegte Geheimnisse der Installation (z. B. die Relay-Tokens des
    /// Status-Servers), die nicht an eine einzelne Session gebunden sind, aber in server- oder
    /// dienstgesteuerten Meldungen gespiegelt werden könnten. Die Registrierung ist idempotent
    /// und wird bewusst niemals aufgehoben: Auch ein rotiertes Alt-Token zu redigieren ist
    /// sicherheitlich unschädlich, das Vergessen einer Abmeldung dagegen wäre ein Leck.</summary>
    /// <param name="secret">Secretwert; leere Werte werden ignoriert.</param>
    public static void RegisterProcessLifetimeSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
            return;
        if (ProcessLifetimeSecrets.TryAdd(secret, 0))
            RegisterSecret(secret);
    }

    private static void RegisterSecret(string secret)
        => RegisteredSecrets.AddOrUpdate(secret, 1, static (_, count) => count + 1);

    private static void UnregisterSecret(string secret)
    {
        while (RegisteredSecrets.TryGetValue(secret, out var count))
        {
            if (count <= 1)
            {
                if (RegisteredSecrets.TryRemove(new KeyValuePair<string, int>(secret, count)))
                    return;
            }
            else if (RegisteredSecrets.TryUpdate(secret, count - 1, count))
            {
                return;
            }
        }
    }

    private static IEnumerable<string?> EffectiveSecrets(IEnumerable<string?> explicitSecrets)
        => RegisteredSecrets.Keys.Cast<string?>().Concat(explicitSecrets);

    /// <summary>Besitzende Registrierung dynamischer Secretwerte für die Lebensdauer einer
    /// Zertifizierung oder Agentensession. Das Dispose entfernt exakt die hier hinzugefügten
    /// Registrierungen wieder; parallel aktive gleiche Secretwerte bleiben referenzzählerbasiert wirksam.</summary>
    public sealed class SecretRegistrationScope : IDisposable
    {
        private readonly object _sync = new();
        private readonly List<string> _secrets = [];
        private bool _disposed;

        /// <summary>Registriert einen zusätzlichen exakt bekannten Secretwert für zentrale Redaction.</summary>
        /// <param name="secret">Secretwert; leere Werte werden ignoriert.</param>
        public void Add(string? secret)
        {
            if (string.IsNullOrWhiteSpace(secret))
                return;
            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                RegisterSecret(secret);
                _secrets.Add(secret);
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            string[] secrets;
            lock (_sync)
            {
                if (_disposed)
                    return;
                _disposed = true;
                secrets = _secrets.ToArray();
                _secrets.Clear();
            }

            foreach (var secret in secrets)
                UnregisterSecret(secret);
        }
    }

    /// <summary>Redigiert dynamische Secretwerte und Secret-Felder in einem Diagnosetext.</summary>
    /// <param name="text">Beliebiger Diagnosetext.</param>
    /// <param name="secrets">Zusätzliche exakt bekannte Secretwerte (Bearer-Token/API-Keys).</param>
    /// <returns>Text ohne die übergebenen Secretwerte und ohne erkannte Secret-Feldinhalte.</returns>
    public static string Redact(string? text, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var redacted = text;
        foreach (var secret in EffectiveSecrets(secrets).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).OrderByDescending(x => x!.Length))
        {
            redacted = redacted.Replace(secret!, "[redacted-secret]", StringComparison.Ordinal);
        }

        redacted = BearerValuePattern().Replace(redacted, "Bearer [redacted-secret]");
        redacted = SecretFieldPattern().Replace(redacted, match => match.Groups["prefix"].Value + "[redacted-secret]");
        return redacted;
    }

    /// <summary>Prüft, ob keiner der übergebenen Secretwerte mehr im Text enthalten ist.</summary>
    public static bool ContainsNoneOf(string? text, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(text))
            return true;
        return EffectiveSecrets(secrets).Where(x => !string.IsNullOrWhiteSpace(x)).All(secret => !text.Contains(secret!, StringComparison.Ordinal));
    }

    [GeneratedRegex(@"Bearer\s+(?<value>[A-Za-z0-9._~+/=-]{8,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerValuePattern();

    [GeneratedRegex(@"(?<prefix>(?:api[_-]?key|access[_-]?token|refresh[_-]?token|client[_-]?secret|password|token)\s*""?\s*[=:]\s*""?)(?<value>[^\s"",}\r\n]{6,})""?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretFieldPattern();
}
