using System.Globalization;
using System.Resources;

namespace Softwareschmiede.App.Localization;

/// <summary>Zentraler, typischerweise statischer Zugriff auf die lokalisierten UI-Texte
/// der modernisierten Orchestrierungs-Oberflächen. Die neutralen Ressourcen sind deutsch;
/// die Satelliten-Ressource <c>UiStrings.en.resx</c> liefert Englisch — jede andere Kultur
/// fällt auf Deutsch zurück. Die Schlüssel sind bewusst flach und sprechend benannt.</summary>
public static class UiStrings
{
    private static readonly ResourceManager Manager =
        new("Softwareschmiede.App.Localization.UiStrings", typeof(UiStrings).Assembly);

    /// <summary>Liefert den lokalisierten Text zum Schlüssel oder den Schlüssel selbst als
    /// sichtbaren Fehlverweis, damit fehlende Einträge in der UI auffallen statt zu verschwinden.</summary>
    public static string Get(string key)
        => Manager.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    /// <summary>Lokalisierter UI-Text (Schlüssel UserPromptStatusPending).</summary>
    public static string UserPromptStatusPending => Get(nameof(UserPromptStatusPending));
    /// <summary>Lokalisierter UI-Text (Schlüssel UserPromptStatusProcessing).</summary>
    public static string UserPromptStatusProcessing => Get(nameof(UserPromptStatusProcessing));
    /// <summary>Lokalisierter UI-Text (Schlüssel UserPromptStatusCompleted).</summary>
    public static string UserPromptStatusCompleted => Get(nameof(UserPromptStatusCompleted));
    /// <summary>Lokalisierter UI-Text (Schlüssel AuditTechnicalDetailBatch).</summary>
    public static string AuditTechnicalDetailBatch => Get(nameof(AuditTechnicalDetailBatch));
    /// <summary>Lokalisierter UI-Text (Schlüssel AuditTechnicalDetailCorrelation).</summary>
    public static string AuditTechnicalDetailCorrelation => Get(nameof(AuditTechnicalDetailCorrelation));
    /// <summary>Lokalisierter UI-Text (Schlüssel UserPromptAttemptsFormat).</summary>
    public static string UserPromptAttemptsFormat => Get(nameof(UserPromptAttemptsFormat));
}
