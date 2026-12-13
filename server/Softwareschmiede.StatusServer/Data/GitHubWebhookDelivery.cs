namespace Softwareschmiede.StatusServer.Data;

/// <summary>Dauerhaft und dedupliziert entgegengenommene GitHub-Webhook-Zustellung.
/// Die Entität ist bewusst noch kein SCM-Arbeitsauftrag; sie ist der authentisch
/// validierte Eingangsbeleg. Unterstützte Zustellungen erzeugen zusätzlich sofort einen
/// SCM-neutralen Arbeitsauftrag; dieser Beleg bleibt davon unabhängig der authentische
/// Rohnachweis der Entgegennahme.</summary>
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

    /// <summary>Der rohe Request-Body der validierten Zustellung, bei Bedarf auf 256 KiB trunkiert.</summary>
    public byte[] RawPayload { get; set; } = [];

    /// <summary>Kleingeschriebener SHA-256-Hexdigest der vollständigen Originalpayload für Diagnose
    /// und Integritätsvergleiche. Der Hash wird immer vor einer etwaigen Trunkierung gebildet.</summary>
    public string PayloadSha256 { get; set; } = string.Empty;

    /// <summary>Ob <see cref="RawPayload"/> wegen der 256-KiB-Grenze trunkiert wurde.</summary>
    public bool RawPayloadTruncated { get; set; }

    /// <summary>UTC-Empfangszeitpunkt der ersten dauerhaften Entgegennahme.</summary>
    public DateTimeOffset ReceivedUtc { get; set; }
}
