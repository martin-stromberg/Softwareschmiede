using System.Text;
using Softwareschmiede.Domain.Exceptions;

namespace Softwareschmiede.Application.Services;

/// <summary>Zentrale fachliche Größenvalidierung für Orchestrierungs-Prompts und Zwischenprompts:
/// höchstens 64 KiB UTF-8-Text. Überschreitungen werden verständlich abgelehnt, niemals trunkiert;
/// leere Prompts sind zulässig (projektbezogen bedeutet leer „kein zusätzlicher Prompt").</summary>
public static class OrchestrationPromptValidator
{
    /// <summary>Fachliche Höchstgröße eines Prompts in UTF-8-Bytes (64 KiB).</summary>
    public const int MaximumUtf8Bytes = 64 * 1024;

    /// <summary>Validiert einen Prompttext gegen die 64-KiB-UTF-8-Grenze.</summary>
    /// <param name="promptText">Der zu prüfende Text; <see langword="null"/> und leer sind zulässig.</param>
    /// <exception cref="PromptTooLongException">Der Text überschreitet die zulässige Größe.</exception>
    public static void Validate(string? promptText)
    {
        if (string.IsNullOrEmpty(promptText))
        {
            return;
        }

        var bytes = Encoding.UTF8.GetByteCount(promptText);
        if (bytes > MaximumUtf8Bytes)
        {
            throw new PromptTooLongException(bytes, MaximumUtf8Bytes);
        }
    }

    /// <summary>Validiert eine Kennung gegen die verbindliche Längengrenze von 128 Zeichen
    /// für Idempotenz-/Korrelationskennungen.</summary>
    /// <param name="value">Die zu prüfende Kennung; <see langword="null"/> ist zulässig.</param>
    /// <param name="fieldName">Fachlicher Name des Felds für die Ablehnungsmeldung.</param>
    /// <exception cref="InvalidOperationException">Die Kennung überschreitet 128 Zeichen.</exception>
    public static void ValidateIdentifier(string? value, string fieldName)
    {
        if (value is not null && value.Length > 128)
        {
            throw new InvalidOperationException(
                $"Die Kennung '{fieldName}' ist mit {value.Length} Zeichen zu lang: Zulässig sind höchstens 128 Zeichen. Der Vorgang wurde nicht gespeichert.");
        }
    }
}
