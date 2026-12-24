using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Domain.Entities;

/// <summary>Zentrale Organisationseinheit der Softwareschmiede.</summary>
public sealed class Project
{
    /// <summary>Eindeutige ID des Projekts.</summary>
    public Guid Id { get; set; }

    /// <summary>Name des Projekts.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Optionale Beschreibung des Projekts.</summary>
    public string? Description { get; set; }

    /// <summary>Datum und Uhrzeit der Erstellung.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Aktueller Status des Projekts.</summary>
    public ProjectStatus Status { get; set; }

    /// <summary>Persistierte SessionId der projektbezogenen Orchestrierungs-Session;
    /// <see langword="null"/>, solange keine Session besteht. Grundlage der kontrollierten
    /// <c>session/load</c>-Fortsetzung am eigenen Projekt.</summary>
    public string? OrchestrationSessionId { get; set; }

    /// <summary>Plugin-ID, mit der die persistierte Orchestrierungs-Session erzeugt wurde;
    /// <see langword="null"/>, solange keine Session besteht. Der Wert bindet spätere
    /// Fortsetzungen an das ursprüngliche Plugin und macht Pluginwechsel als kontrollierten
    /// Neuaufbau statt als stillen Session-Mix erkennbar.</summary>
    public string? OrchestrationSessionPluginId { get; set; }

    /// <summary>Fingerabdruck des Modus und des wirksamen Orchestrierungsregelwerks, mit dem die
    /// persistierte Orchestrierungs-Session erzeugt wurde; <see langword="null"/>, solange keine
    /// Session besteht. Eine geladene ACP-Konversation enthält den Vertragskontext ihres
    /// Erzeugungszeitpunkts (altes Regelwerk, alten Modus) und kann ihn nicht zurücknehmen —
    /// darum ist <c>session/load</c> nur bei exakt übereinstimmendem Fingerabdruck zulässig;
    /// jede Abweichung erzwingt den kontrollierten Neuaufbau einer frischen Konversation.</summary>
    public string? OrchestrationSessionFingerprint { get; set; }

    /// <summary>Projektbezogener Orchestrierungs-Prompt (unbegrenztes Textfeld);
    /// <see langword="null"/> oder leer bedeutet „kein zusätzlicher Prompt".</summary>
    public string? OrchestrationPrompt { get; set; }

    /// <summary>Projektbezogener Schalter der smarten Orchestrierung: Bei deaktiviertem Schalter
    /// ist die automatische Verarbeitung dieses Projekts ausgeschaltet — neue eingehende Ereignisse
    /// werden an der Ingestion endgültig abgelehnt und nicht nachgeholt (nachvollziehbar ausgewiesen),
    /// bereits durable vorgehaltene Ereignisse werden weder gebündelt noch zugestellt, und es wird
    /// für ereignisgetriebene Arbeit weder ein Host noch eine Session erzeugt oder wiederhergestellt
    /// (auch nicht über Rescan oder Anwendungsneustart).
    /// Bereits durable aufgenommene Ereignisse bleiben erhalten und werden bei erneuter
    /// Aktivierung sequenzgetreu fortgesetzt; laufende Turns werden niemals hart abgebrochen,
    /// und Benutzer-Zwischenprompts bleiben als ausdrückliche Anwenderaktionen zustellbar —
    /// konsistent auch über Rescan, Pluginwechsel-Merkliste und Anwendungsneustart hinweg.
    /// Der sichere Default ist <see langword="false"/> — Bestands- und Neuprojekte starten
    /// deaktiviert; die Aktivierung ist ein bewusster Opt-in des Anwenders je Projekt.</summary>
    public bool SmartOrchestrationEnabled { get; set; }

    /// <summary>Projektbezogene Pause der Orchestrierung: unterbindet neue Orchestrierungsschritte,
    /// ohne laufende Verarbeitung zu zerstören.</summary>
    public bool OrchestrationPaused { get; set; }

    /// <summary>Optionaler UTC-Endzeitpunkt einer befristeten projektbezogenen Orchestrierungspause;
    /// <see langword="null"/> bedeutet bei gesetztem <see cref="OrchestrationPaused"/> eine unbefristete Pause.</summary>
    public DateTimeOffset? OrchestrationPausedUntilUtc { get; set; }

    /// <summary>Persistierter Übergangszustand der Orchestrierung beim Moduswechsel. Der Wert
    /// <see cref="ProjectOrchestrationTransitionState.Completing"/> bedeutet fachlich
    /// „Abschluss findet statt“: bereits zugestellte Verarbeitung wird abgeschlossen, neue
    /// Ereignisse werden nicht mehr zugestellt.</summary>
    public ProjectOrchestrationTransitionState OrchestrationTransitionState { get; set; }

    /// <summary>Zugeordnete Git-Repositories.</summary>
    public List<GitRepository> Repositories { get; set; } = [];

    /// <summary>Aufgaben des Projekts.</summary>
    public List<WorkItem> WorkItems { get; set; } = [];
}
