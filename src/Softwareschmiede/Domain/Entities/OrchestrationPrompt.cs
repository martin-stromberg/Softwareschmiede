namespace Softwareschmiede.Domain.Entities;

/// <summary>Persistierter globaler Orchestrierungs-Prompt nach dem <see cref="PromptTemplate"/>-Muster.
/// Der Prompt wird bewusst nicht in <c>AppSetting.Value</c> (Limit 2000 Zeichen) gehalten, sondern in
/// einem eigenen Datensatz mit unbegrenztem Textfeld, Aktualisierungszeitpunkt und optionaler
/// Hash-Information. Die Singleton-Zeile trägt den Schlüssel <see cref="GlobalKey"/>.</summary>
public sealed class OrchestrationPrompt
{
    /// <summary>Schlüssel der globalen Orchestrierungs-Prompt-Zeile (Singleton).</summary>
    public const string GlobalKey = "global";

    /// <summary>Eindeutige ID des Datensatzes.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Eindeutiger fachlicher Schlüssel des Prompt-Datensatzes.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Prompttext (unbegrenztes Textfeld; leer bedeutet „kein globaler Prompt").</summary>
    public string PromptText { get; set; } = string.Empty;

    /// <summary>SHA-256-Hash (hex, kleingeschrieben) des aktuellen Prompttexts als Versions-/Integritätsinfo.</summary>
    public string? TextSha256 { get; set; }

    /// <summary>Zeitpunkt der letzten Aktualisierung.</summary>
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}
