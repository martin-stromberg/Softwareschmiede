using System.Diagnostics;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Domain.Interfaces;

/// <summary>KI-Plugin Interface. Startet den CLI-Prozess und gibt ihn zurück.</summary>
public interface IAiPlugin : IPlugin
{
    /// <summary>Startet den CLI-Prozess mit optionalen Parametern und gibt ProcessStartInfo zurück.</summary>
    /// <param name="localRepoPath">Lokaler Pfad des Arbeitsverzeichnisses.</param>
    /// <param name="parameters">Optionale Parameter (z.B. Session-ID für --continue).</param>
    /// <param name="ct">Cancellation Token.</param>
    /// <returns>ProcessStartInfo zum Starten des CLI-Prozesses.</returns>
    Task<ProcessStartInfo> StartCliAsync(string localRepoPath, string? parameters = null, CancellationToken ct = default);

    /// <summary>Gibt einen Hinweis auf den erwarteten Fenstertitel des CLI-Prozesses zurück (optional).</summary>
    /// <param name="workItemId">Aufgaben-ID für Identifikation.</param>
    string GetProcessWindowTitle(Guid workItemId);

    /// <summary>Gibt an, ob das Plugin Session-Fortsetzung unterstützt.</summary>
    bool SupportsSessionContinuation();

    /// <summary>Prüft ob das Plugin verfügbar ist.</summary>
    /// <param name="ct">Cancellation Token.</param>
    Task<bool> CheckHealthAsync(CancellationToken ct = default);

    /// <summary>Terminal-Fähigkeiten der CLI (PTY-Unterstützung/-Bedarf).</summary>
    TerminalProviderCapabilities TerminalCapabilities { get; }

    /// <summary>Liefert die Startbeschreibung für den interaktiven Terminal-Pfad.</summary>
    /// <param name="localRepoPath">Lokaler Pfad des Arbeitsverzeichnisses.</param>
    /// <param name="parameters">Optionale Parameter (z.B. Session-ID für --continue).</param>
    /// <param name="ct">Cancellation Token.</param>
    /// <returns>Die <see cref="TerminalSessionStartSpec"/> für den Session-Start.</returns>
    Task<TerminalSessionStartSpec> GetTerminalStartSpecAsync(string localRepoPath, string? parameters = null, CancellationToken ct = default);

    /// <summary>Liefert die Startbeschreibung für den ACP-Pfad (Agent Client Protocol über stdio).
    /// Plugins ohne ACP-Fähigkeit liefern <c>null</c> (Default) und deklarieren
    /// <see cref="TerminalProviderCapabilities.SupportsAcp"/> nicht.</summary>
    /// <param name="localRepoPath">Lokaler Pfad des Arbeitsverzeichnisses.</param>
    /// <param name="parameters">Optionale Parameter (z.B. Session-ID für Fortsetzung).</param>
    /// <param name="ct">Cancellation Token.</param>
    /// <returns>Die <see cref="AcpSessionSpec"/> für den Session-Start oder <c>null</c> ohne ACP-Fähigkeit.</returns>
    Task<AcpSessionSpec?> GetAcpSessionSpecAsync(string localRepoPath, string? parameters = null, CancellationToken ct = default)
        => Task.FromResult<AcpSessionSpec?>(null);
}
