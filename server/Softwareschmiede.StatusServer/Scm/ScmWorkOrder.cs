using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.StatusServer.Scm;

/// <summary>Persistenter, SCM-neutraler Transport-Arbeitsauftrag des StatusServers.
/// Der Auftrag ist bewusst keine Aufgabe (WorkItem) der Softwareschmiede; er puffert
/// lediglich ein generisches SCM-Ereignis, bis eine App-Instanz es übernimmt und einen
/// groben Endstatus zurückmeldet. Providerdetails stehen ausschließlich als opaque
/// Zeichenfolgen bzw. im generischen Ereignis-JSON, nicht als typisierte Abhängigkeit.</summary>
public sealed class ScmWorkOrder
{
    /// <summary>Eindeutige serverseitige Auftrags-Id.</summary>
    public Guid Id { get; set; }

    /// <summary>SCM-Typ bzw. Provider-Präfix des generischen Ereignismodells.</summary>
    public string ScmType { get; set; } = string.Empty;

    /// <summary>Opaque, provider- und instanzenbezogene Installationsidentität. Sie ist
    /// Teil der fachlichen Auftragsidentität und verhindert eine instanzübergreifende
    /// Zusammenfassung von Meldungen überlappender Repositories.</summary>
    public string ProviderInstallationKey { get; set; } = string.Empty;

    /// <summary>Serverseitig getrennte Consumer-Art dieses Transportauftrags.</summary>
    public ScmWorkOrderConsumerKind ConsumerKind { get; set; } = ScmWorkOrderConsumerKind.Classic;

    /// <summary>Stabler Schlüssel des logischen Ereignisstroms, dem dieser Auftrag angehört.</summary>
    public string EventStreamKey { get; set; } = string.Empty;

    /// <summary>Monotone serverseitige Transportsequenz innerhalb von <see cref="EventStreamKey"/>.</summary>
    public long ServerSequence { get; set; }

    /// <summary>Normalisierter SCM-Host des Ereignisursprungs.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Stabile providerseitige Repository-Identität des generischen Modells.</summary>
    public string RepositoryId { get; set; } = string.Empty;

    /// <summary>Numerische providerseitige Repository-Id, sofern das SCM eine solche kennt.</summary>
    public string? NumericRepositoryId { get; set; }

    /// <summary>Kanonischer Repository-Besitzer.</summary>
    public string RepositoryOwner { get; set; } = string.Empty;

    /// <summary>Kanonischer Repository-Name.</summary>
    public string RepositoryName { get; set; } = string.Empty;

    /// <summary>SCM-neutrales, logisches Ereignistyp-Kennzeichen (z. B. issue-opened).</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Art der fachlichen Ursprungsreferenz als Text (z. B. Issue oder PullRequest).</summary>
    public string ReferenceKind { get; set; } = string.Empty;

    /// <summary>Nummer der fachlichen Ursprungsreferenz.</summary>
    public int ReferenceNumber { get; set; }

    /// <summary>Stabile providerseitige Node-/Objekt-Id der Ursprungsreferenz.</summary>
    public string ReferenceNodeId { get; set; } = string.Empty;

    /// <summary>Öffentliche URL der beobachteten Inhaltsversion bzw. des Ursprungselements.</summary>
    public string ReferenceUrl { get; set; } = string.Empty;

    /// <summary>Fachlicher UTC-Zeitpunkt des Ereignisses.</summary>
    public DateTimeOffset EventTimestampUtc { get; set; }

    /// <summary>Aktueller grober Transportstatus.</summary>
    public ScmWorkOrderStatus Status { get; set; }

    /// <summary>Serialisierte <c>ScmEventObservation</c> im generischen SCM-Modell.</summary>
    public string EventJson { get; set; } = string.Empty;

    /// <summary>Inhalts- und versionsbewusster Ereignisschlüssel des generischen Modells.</summary>
    public string EventKey { get; set; } = string.Empty;

    /// <summary>Installationsbezogener, body-unabhängiger Versionsschlüssel desselben
    /// SCM-Inhalts. Für die hier gepufferten Erstellungsereignisse ist er die robuste
    /// Reconciliation-Grenze: Eine später über die API gelesene, inzwischen bearbeitete
    /// Version desselben Erstellungsereignisses darf keinen zweiten Auftrag erzeugen.</summary>
    public string EventVersionKey { get; set; } = string.Empty;

    /// <summary>Installationsbezogener fachlicher Deduplizierungsschlüssel des Auftrags.</summary>
    public string DeduplicationKey { get; set; } = string.Empty;

    /// <summary>Opaque Kennung des providerseitigen Eingangsbelegs zu Diagnosezwecken.</summary>
    public string? SourceDeliveryKey { get; set; }

    /// <summary>Anzahl bereits erfolgter Zustellversuche. Ein Zustellversuch ist jede Zustellung
    /// an eine Instanz: Sie wird gezählt, sobald die Instanz ein Ergebnis meldet (Verarbeitungsfehler
    /// oder Nichtzuständigkeits-Freigabe) — oder, bei einer verlorenen Zustellung ohne jede Endmeldung
    /// (Absturz/Neustart der Instanz), sobald die abgelaufene Lease von einer Instanz übernommen wird.</summary>
    public int AttemptCount { get; set; }

    /// <summary>Frühester Zeitpunkt, ab dem der Auftrag erneut fällig ist.</summary>
    public DateTimeOffset? NextAttemptUtc { get; set; }

    /// <summary>Besitzer der aktuell gültigen Reservierung.</summary>
    public string? LeaseOwner { get; set; }

    /// <summary>Ablaufzeitpunkt der aktuellen Reservierung.</summary>
    public DateTimeOffset? LeaseUntilUtc { get; set; }

    /// <summary>Besitzer der letzten Nichtzuständigkeits-Freigabe. Der Server kennt keine
    /// Instanzregistrierung; über diese Spalte kann er dennoch denselben Verbraucher nach einer
    /// Freigabe zeitlich dämpfen, ohne die Zustellung an andere Instanzen zu verzögern.</summary>
    public string? LastReleaseOwner { get; set; }

    /// <summary>Frühester Zeitpunkt, ab dem <see cref="LastReleaseOwner"/> den Auftrag erneut
    /// reservieren darf. Für alle anderen Instanzen bleibt der Auftrag sofort abholbar.</summary>
    public DateTimeOffset? ReleaseBackoffUntilUtc { get; set; }

    /// <summary>Letzte gekürzte Fehlerdiagnose der Verarbeitung.</summary>
    public string? LastError { get; set; }

    /// <summary>UTC-Erstellungszeitpunkt des Auftragsdatensatzes.</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>UTC-Zeitpunkt der letzten Auftragsänderung.</summary>
    public DateTimeOffset UpdatedUtc { get; set; }

    /// <summary>UTC-Endzeitpunkt einer erfolgreichen Verarbeitung.</summary>
    public DateTimeOffset? CompletedUtc { get; set; }

    /// <summary>UTC-Endzeitpunkt der dauerhaft fehlgeschlagenen Verarbeitung.</summary>
    public DateTimeOffset? FailedUtc { get; set; }
}
