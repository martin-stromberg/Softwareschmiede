namespace Softwareschmiede.Domain.Enums;

/// <summary>Globaler Verarbeitungsmodus eingehender SCM-Ereignisse. Die Dimension steht über
/// den klassischen Dimensionen Beobachtungsweg und Kontomodus: Im smarten Modus ist der
/// Beobachtungsweg implizit die GitHub-App und der klassische Pull-/Inbox-Weg ist hart
/// ausgeschlossen.</summary>
public enum ScmProcessingMode
{
    /// <summary>Bisherige klassische Überwachung mit Pull-/Inbox- oder klassischem
    /// GitHub-App-Beobachtungsweg, Keyword- und Kontomoduslogik.</summary>
    ClassicMonitoring = 0,

    /// <summary>Smarte projektverankerte Orchestrierung über die GitHub-App und den separaten
    /// smarten Consumer-Transport.</summary>
    SmartOrchestration = 1,
}
