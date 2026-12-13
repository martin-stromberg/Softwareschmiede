using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.App.ViewModels;

/// <summary>Auswahloption des globalen SCM-Verarbeitungsmodus (Steuerwert + Anzeige-Label).</summary>
/// <param name="Mode">Der technische Modus.</param>
/// <param name="Label">Die verbindliche deutsche Benutzerbezeichnung.</param>
public sealed record ScmProcessingModeOption(ScmProcessingMode Mode, string Label)
{
    /// <summary>Klassische Überwachung.</summary>
    public static readonly ScmProcessingModeOption Classic = new(ScmProcessingMode.ClassicMonitoring, "Klassische Überwachung");

    /// <summary>Smarte Orchestrierung.</summary>
    public static readonly ScmProcessingModeOption Smart = new(ScmProcessingMode.SmartOrchestration, "Smarte Orchestrierung");

    /// <summary>Alle verfügbaren Optionen in UI-Reihenfolge.</summary>
    public static IReadOnlyList<ScmProcessingModeOption> All { get; } = [Classic, Smart];

    /// <summary>Liefert die Option zu einem technischen Modus; unbekannte Werte fallen auf klassisch zurück.</summary>
    public static ScmProcessingModeOption ForMode(ScmProcessingMode mode)
        => mode == ScmProcessingMode.SmartOrchestration ? Smart : Classic;

    /// <inheritdoc/>
    public override string ToString() => Label;
}

/// <summary>Auswahloption eines zertifizierten Orchestrierungs-Plugins.</summary>
/// <param name="PluginId">Die technische Plugin-ID.</param>
/// <param name="Label">Der Anzeigename.</param>
public sealed record OrchestrationPluginSelectionOption(string PluginId, string Label)
{
    /// <inheritdoc/>
    public override string ToString() => Label;
}
