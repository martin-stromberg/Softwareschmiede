using System.Text.RegularExpressions;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Zentrale geheimnisredigierende Textbehandlung der Orchestrierung. Dynamische
/// Bearer-Token und API-Keys werden exakt ersetzt; zusätzlich werden typische Secret-Felder
/// in JSON-/Konfigurations-/Schlüssel=Wert-Texten maskiert. Die Methode ist bewusst rein
/// geheimnisfrei und wirft bei leerem Eingabetext keine Ausnahme.</summary>
public static partial class OrchestrationSecretRedactor
{
    /// <summary>Redigiert dynamische Secretwerte und Secret-Felder in einem Diagnosetext.</summary>
    /// <param name="text">Beliebiger Diagnosetext.</param>
    /// <param name="secrets">Zusätzliche exakt bekannte Secretwerte (Bearer-Token/API-Keys).</param>
    /// <returns>Text ohne die übergebenen Secretwerte und ohne erkannte Secret-Feldinhalte.</returns>
    public static string Redact(string? text, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var redacted = text;
        foreach (var secret in secrets.Where(x => !string.IsNullOrWhiteSpace(x)).OrderByDescending(x => x!.Length))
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
        return secrets.Where(x => !string.IsNullOrWhiteSpace(x)).All(secret => !text.Contains(secret!, StringComparison.Ordinal));
    }

    [GeneratedRegex(@"Bearer\s+(?<value>[A-Za-z0-9._~+/=-]{8,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerValuePattern();

    [GeneratedRegex(@"(?<prefix>(?:api[_-]?key|access[_-]?token|refresh[_-]?token|client[_-]?secret|password|token)\s*""?\s*[=:]\s*""?)(?<value>[^\s"",}\r\n]{6,})""?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretFieldPattern();
}
