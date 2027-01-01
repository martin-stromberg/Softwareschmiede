using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Ergebnis der GitHub-spezifischen Transformation eines bereits validierten
/// Webhook-Payloads. Nicht unterstützte Ereignisse sind kein Fehler und erzeugen nach
/// durable Rohablage bewusst keinen Auftrag.</summary>
/// <param name="IsSupported">Ob das Ereignis im freigegebenen Transformationsumfang liegt.</param>
/// <param name="WorkOrder">Die SCM-neutrale Auftragseingabe bei unterstützten Ereignissen.</param>
public sealed record GitHubWebhookTransformationResult(bool IsSupported, ScmWorkOrderInput? WorkOrder)
{
    /// <summary>Ergebnis für ein außerhalb des Umfangs liegendes Ereignis.</summary>
    public static GitHubWebhookTransformationResult Unsupported { get; } = new(false, null);
}

/// <summary>Fachlich oder technisch unvollständige Payload eines unterstützten GitHub-Ereignisses.
/// Die Ausnahme verhindert die durable Annahme, damit GitHub die Zustellung später wiederholt.</summary>
public sealed class GitHubWebhookTransformationException : Exception
{
    /// <summary>Erstellt die Transformationsausnahme.</summary>
    /// <param name="message">Die providerbezogene Diagnose.</param>
    public GitHubWebhookTransformationException(string message) : base(message) { }
}
