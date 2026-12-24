namespace Softwareschmiede.StatusServer.Data;

/// <summary>Öffentliche, nicht geheime Metadaten einer serverseitig verwalteten
/// GitHub-App-Anbindung. Private Key und Webhook Secret sind bewusst nicht Teil
/// dieser Entität und liegen ausschließlich im geschützten SecretStorage.</summary>
public sealed class GitHubAppConnection
{
    /// <summary>Eindeutige, serverseitig vergebene Anbindungs-Id. Sie unterscheidet
    /// auch mehrere Anbindungen derselben GitHub App voneinander.</summary>
    public Guid Id { get; set; }

    /// <summary>Anzeigename der GitHub App bzw. Anbindung.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Die numerische GitHub-App-Id.</summary>
    public long AppId { get; set; }

    /// <summary>Zeitpunkt der Anlage (UTC).</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Zeitpunkt der letzten Aktualisierung (UTC).</summary>
    public DateTimeOffset UpdatedUtc { get; set; }

    /// <summary>Anzahl der wegen ungültiger Signatur/Secret am Webhook-Eingang mit
    /// <c>401</c> abgelehnten Zustellungen dieser Anbindung. Der Zähler macht den
    /// für GitHub endgültig verlustigen Fehlerzustand ohne Log-Lektüre sichtbar;
    /// er wird niemals automatisch zurückgesetzt.</summary>
    public long RejectedWebhookDeliveryCount { get; set; }

    /// <summary>Zeitpunkt der zuletzt abgelehnten Webhook-Zustellung (UTC);
    /// <see langword="null"/>, solange keine Ablehnung gezählt wurde.</summary>
    public DateTimeOffset? LastRejectedWebhookUtc { get; set; }
}
