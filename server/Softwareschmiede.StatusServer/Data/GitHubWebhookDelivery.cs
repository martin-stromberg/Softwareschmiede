namespace Softwareschmiede.StatusServer.Data;

/// <summary>Dauerhaft und dedupliziert entgegengenommene GitHub-Webhook-Zustellung.
/// Die Entität ist bewusst noch kein SCM-Arbeitsauftrag; sie ist der authentisch
/// validierte Eingangsbeleg, aus dem ein späterer Verarbeitungsschritt das generische
/// SCM-Ereignis und den Arbeitsauftrag erzeugt.</summary>
public sealed class GitHubWebhookDelivery
{
    /// <summary>Eindeutige serverseitige Datensatz-Id.</summary>
    public Guid Id { get; set; }

    /// <summary>Serverseitige Id der GitHub-App-Anbindung, deren Webhook Secret zur
    /// erfolgreichen Signaturprüfung verwendet wurde.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>Normalisierte GitHub-Delivery-Kennung aus <c>X-GitHub-Delivery</c>.
    /// Sie ist eindeutig und verhindert die erneute Entgegennahme derselben Zustellung.</summary>
    public string DeliveryId { get; set; } = string.Empty;

    /// <summary>GitHub-Ereignistyp aus <c>X-GitHub-Event</c> (z. B. <c>issues</c>).</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Der unveränderte rohe Request-Body der validierten Zustellung.</summary>
    public byte[] RawPayload { get; set; } = [];

    /// <summary>Kleingeschriebener SHA-256-Hexdigest der rohen Payload für Diagnose
    /// und Integritätsvergleiche, ohne die Payload erneut lesen zu müssen.</summary>
    public string PayloadSha256 { get; set; } = string.Empty;

    /// <summary>UTC-Empfangszeitpunkt der ersten dauerhaften Entgegennahme.</summary>
    public DateTimeOffset ReceivedUtc { get; set; }
}
