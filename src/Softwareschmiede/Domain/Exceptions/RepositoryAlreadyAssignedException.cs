namespace Softwareschmiede.Domain.Exceptions;

/// <summary>Wird ausgelöst, wenn ein Repository einem Projekt zugeordnet werden soll, dessen
/// kanonische Adresse bereits einem (auch archivierten) Projekt zugeordnet ist.</summary>
public sealed class RepositoryAlreadyAssignedException : InvalidOperationException
{
    /// <summary>Erstellt eine neue Instanz der <see cref="RepositoryAlreadyAssignedException"/>.</summary>
    /// <param name="repositoryName">Anzeigename des abgelehnten Repositories.</param>
    /// <param name="projectName">Name des Projekts, dem die Adresse bereits zugeordnet ist.</param>
    /// <param name="conflict">Gibt an, ob die bestehende Zuordnung Teil eines unaufgelösten
    /// Mehrfachzuordnungs-Konflikts aus einem Altbestand ist.</param>
    public RepositoryAlreadyAssignedException(string repositoryName, string projectName, bool conflict)
        : base(conflict
            ? $"Das Repository '{repositoryName}' kann nicht zugeordnet werden: Dieselbe Repository-Adresse ist bereits dem Projekt '{projectName}' zugeordnet, das Teil einer unaufgelösten Mehrfachzuordnung aus einem älteren Datenbestand ist. Lösen Sie zuerst den bestehenden Konflikt, indem Sie die Zuordnung in einem der betroffenen Projekte entfernen."
            : $"Das Repository '{repositoryName}' kann nicht zugeordnet werden: Dieselbe Repository-Adresse ist bereits dem Projekt '{projectName}' zugeordnet. Ein Repository kann nur einem einzigen Projekt zugehören — auch archivierte Projekte halten ihre Zuordnung. Entfernen Sie die bestehende Zuordnung, um das Repository erneut zuzuordnen.")
    {
        RepositoryName = repositoryName;
        ProjectName = projectName;
        IsConflicted = conflict;
    }

    /// <summary>Anzeigename des abgelehnten Repositories.</summary>
    public string RepositoryName { get; }

    /// <summary>Name des Projekts mit der bestehenden Zuordnung.</summary>
    public string ProjectName { get; }

    /// <summary>Gibt an, ob die bestehende Zuordnung konfliktmarkiert ist.</summary>
    public bool IsConflicted { get; }
}
