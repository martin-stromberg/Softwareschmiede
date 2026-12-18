namespace Softwareschmiede.Domain.Entities;

/// <summary>Git-Repository, das einem Projekt zugeordnet ist.</summary>
public sealed class GitRepository
{
    /// <summary>Eindeutige ID des Repositories.</summary>
    public Guid Id { get; set; }

    /// <summary>ID des zugehörigen Projekts.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Plugin-Typ, z.B. "GitHub".</summary>
    public string PluginType { get; set; } = string.Empty;

    /// <summary>URL des Repositories.</summary>
    public string RepositoryUrl { get; set; } = string.Empty;

    /// <summary>Name des Repositories.</summary>
    public string RepositoryName { get; set; } = string.Empty;

    /// <summary>Gibt an, ob das Repository aktiv ist.</summary>
    public bool Active { get; set; } = true;

    /// <summary>Kanonischer Eindeutigkeitsschlüssel der Repository-Adresse
    /// (<c>{pluginFamilie}|{kanonischer-alias}</c>, kleingeschrieben). Grundlage der
    /// datenbankseitigen Eindeutigkeit; <see langword="null"/> nur bei noch nicht
    /// backgefüllten Altbeständen während des Upgrade-Übergangs.</summary>
    public string? CanonicalAddress { get; set; }

    /// <summary>Kennzeichnet eine historische Mehrfachzuordnung desselben kanonischen
    /// Repository-Schlüssels in Altbeständen. Konfliktmarkierte Repositories gelten als nicht
    /// eindeutig zugeordnet, sind in der Oberfläche sichtbar und bleiben auflösbar; sie sind
    /// vom gefilterten Eindeutigkeitsindex ausgenommen.</summary>
    public bool UniquenessConflict { get; set; }

    /// <summary>Gibt an, ob neu angelegte Issues dieses Repositorys für die Issue-Aufbereitung
    /// überwacht werden (wirkt nur gemeinsam mit dem globalen Funktionsschalter
    /// <c>scm.issueaufbereitung.enabled</c>).</summary>
    public bool IssuePreparationEnabled { get; set; }

    /// <summary>Konfigurierter Basis-Branch, von dem neue Feature-Branches abgezweigt werden. <c>null</c> bedeutet: Remote-Standard-Branch wird verwendet.</summary>
    public string? DefaultSourceBranchName { get; set; }

    /// <summary>Optionale Startkonfiguration für Repository-Startskripte.</summary>
    public RepositoryStartConfiguration? StartConfiguration { get; set; }

    /// <summary>Optionale Konfiguration für ein nach dem Klonen automatisch ausgeführtes Initialisierungsskript.</summary>
    public RepositoryInitializationConfiguration? InitializationConfiguration { get; set; }

    /// <summary>Navigationseigenschaft zum übergeordneten Projekt.</summary>
    public Project Project { get; set; } = null!;

    /// <summary>Diff-Ergebnisse für dieses Repository (optionale Zuordnung für Kontext).</summary>
    public List<DiffResult> DiffResults { get; set; } = [];
}
