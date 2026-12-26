using System.Text.Json.Serialization;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.StatusContracts;

/// <summary>Versionskonstante der HTTP-Pull-Abholschnittstelle für SCM-Arbeitsaufträge.
/// Die Version bleibt 1, weil das Übertragungsformat (Routen, Felder, Typen) unverändert ist;
/// semantische Präzisierungen der serverseitigen Zustandsautomaten — insbesondere die endliche
/// Zählung von Zustellversuchen über Release-, Failure- und Lease-Ablauf-Pfade hinweg — sind
/// innerhalb von v1 dokumentierte Serverspezifikation (siehe <see cref="ScmWorkOrderReleaseRequest"/>
/// und <c>docs/help/status-webseite/api.md</c>). Ein Versionswechsel könnte ältere Clients ohnehin
/// nicht vor der serverseitigen Endlichkeit bewahren, weil die Zählung eine reine Servereigenschaft ist.</summary>
public static class ScmWorkOrderPullProtocolVersion
{
    /// <summary>Die aktuell unterstützte Vertragsversion.</summary>
    public const int Current = 1;
}

/// <summary>Serverseitig getrennte Verarbeitungsart eines SCM-Arbeitsauftrags.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ScmWorkOrderConsumerKind>))]
public enum ScmWorkOrderConsumerKind
{
    /// <summary>Die klassische Überwachung.</summary>
    Classic,

    /// <summary>Die smarte KI-Orchestrierung.</summary>
    SmartOrchestration,

    /// <summary>Die neu aufgebaute eigenständige Orchestrierung (Neuorientierung).
    /// Eine additive, vollständig getrennte Consumer-Art: Serverseitig verhält sie sich
    /// in jeder Auswertung wie eine eigene eigenständige Art — eigener Fanout, eigene
    /// Ereignisströme, eigene Deduplizierung und eigene Watermarks.</summary>
    SmartOrchestrationV2,
}

/// <summary>Transportdarstellung eines SCM-neutralen Arbeitsauftrags für die Abholung durch eine Softwareschmiede-Instanz.</summary>
/// <param name="OrderId">Die serverseitig eindeutige Auftrags-Id.</param>
/// <param name="ScmType">Der SCM-Typ bzw. Provider-Präfix des generischen Ereignismodells.</param>
/// <param name="ProviderInstallationKey">Die opaque provider- und installationsbezogene Identität.</param>
/// <param name="EventType">Das SCM-neutrale logische Ereignistyp-Kennzeichen.</param>
/// <param name="ReferenceKind">Die Art der fachlichen Ursprungsreferenz als Text.</param>
/// <param name="ReferenceNumber">Die Nummer der fachlichen Ursprungsreferenz.</param>
/// <param name="ReferenceNodeId">Die stabile providerseitige Objekt-Id der Ursprungsreferenz.</param>
/// <param name="ReferenceUrl">Die öffentliche URL der beobachteten Inhaltsversion.</param>
/// <param name="EventTimestampUtc">Der fachliche UTC-Zeitpunkt des Ereignisses.</param>
/// <param name="AttemptCount">Die Anzahl bereits erfolgter Zustellversuche: gemeldete Verarbeitungsfehler,
/// Nichtzuständigkeits-Freigaben sowie verlorene Zustellungen (Lease-Ablauf ohne Endmeldung).</param>
/// <param name="CreatedUtc">Der UTC-Erstellungszeitpunkt des Auftragsdatensatzes.</param>
/// <param name="LeaseUntilUtc">Der Ablaufzeitpunkt der aktuellen Reservierung, sofern vorhanden.</param>
/// <param name="Event">Die vollständige Beobachtung im generischen SCM-Ereignismodell.</param>
/// <param name="ServerSequence">Die monotone serverseitige Transportsequenz des logischen Ereignisstroms.</param>
/// <param name="ConsumerKind">Die serverseitig getrennte Consumer-Art dieses Transportauftrags.</param>
public sealed record ScmWorkOrderDto(
    Guid OrderId,
    string ScmType,
    string ProviderInstallationKey,
    string EventType,
    string ReferenceKind,
    int ReferenceNumber,
    string ReferenceNodeId,
    string ReferenceUrl,
    DateTimeOffset EventTimestampUtc,
    int AttemptCount,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? LeaseUntilUtc,
    ScmEventObservation Event,
    long ServerSequence = 0,
    ScmWorkOrderConsumerKind ConsumerKind = ScmWorkOrderConsumerKind.Classic);

/// <summary>Antwort des pending-Abrufs der SCM-Arbeitsauftrags-Pullschnittstelle.</summary>
/// <param name="ProtocolVersion">Die vom Server verwendete Vertragsversion.</param>
/// <param name="Orders">Die aktuell abholbaren Aufträge; bei einem Leerabruf eine leere Liste.</param>
public sealed record ScmWorkOrderPendingResponse(
    int ProtocolVersion,
    IReadOnlyList<ScmWorkOrderDto> Orders);

/// <summary>Anfrage zur Reservierung oder Verlängerung eines SCM-Arbeitsauftrags.</summary>
/// <param name="InstanceId">Die eindeutige Instanzkennung der reservierenden Softwareschmiede.</param>
/// <param name="LeaseDurationSeconds">Die gewünschte Lease-Dauer in Sekunden.</param>
/// <param name="ConsumerKind">Die deklarierte Consumer-Art; fehlende Werte bedeuten aus Mischstandsgründen klassisch.</param>
public sealed record ScmWorkOrderClaimRequest(
    string InstanceId,
    int LeaseDurationSeconds,
    ScmWorkOrderConsumerKind? ConsumerKind = null);

/// <summary>Antwort auf eine Reservierung oder Lease-Verlängerung.</summary>
/// <param name="Claimed"><see langword="true"/>, wenn der Aufrufer die Reservierung hält.</param>
/// <param name="Order">Der reservierte Auftrag im generischen SCM-Modell bei erfolgreicher Reservierung.</param>
/// <param name="LeaseUntilUtc">Der tatsächliche Ablaufzeitpunkt der Lease bei erfolgreicher Reservierung.</param>
/// <param name="Reason">Der maschinenlesbare Ablehnungsgrund bei verlorener oder unzulässiger Reservierung.</param>
public sealed record ScmWorkOrderClaimResponse(
    bool Claimed,
    ScmWorkOrderDto? Order,
    DateTimeOffset? LeaseUntilUtc,
    string? Reason);

/// <summary>Anfrage zur Freigabe einer eigenen Reservierung. Ein Release ist die
/// Nichtzuständigkeitsmeldung der Instanz und damit kein neutraler Vorgang mehr: Der Server zählt
/// ihn als Zustellversuch, dämpft die erneute Reservierung durch denselben Besitzer über eine
/// gestaffelte Sperrfrist (andere Instanzen bleiben unverzögert abholberechtigt) und überführt den
/// Auftrag nach Erreichen der maximalen Zustellversuchszahl in den sichtbaren Endstatus
/// <c>Failed</c>, aus dem ihn nur eine administrative erneute Freigabe zurückholt.</summary>
/// <param name="InstanceId">Die eindeutige Instanzkennung des aktuellen Reservierungsbesitzers.</param>
/// <param name="ConsumerKind">Die deklarierte Consumer-Art; fehlende Werte bedeuten aus Mischstandsgründen klassisch.</param>
public sealed record ScmWorkOrderReleaseRequest(string InstanceId, ScmWorkOrderConsumerKind? ConsumerKind = null);

/// <summary>Antwort auf die Freigabe einer Reservierung.</summary>
/// <param name="Released"><see langword="true"/>, wenn die eigene Reservierung freigegeben wurde.</param>
/// <param name="Reason">Der maschinenlesbare Ablehnungsgrund, falls keine Freigabe erfolgte.</param>
/// <param name="OrderStatus">Der serverseitig resultierende grobe Auftragsstatus als Text, sofern
/// ermittelbar — damit ein aktueller Client erkennen kann, wenn dieser Release den Auftrag terminal
/// gemacht hat. Additives v1-Feld; ältere Server liefern es nicht.</param>
public sealed record ScmWorkOrderReleaseResponse(bool Released, string? Reason, string? OrderStatus = null);

/// <summary>Grob gemeldeter Endzustand der Verarbeitung eines SCM-Arbeitsauftrags.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ScmWorkOrderCompletionKind>))]
public enum ScmWorkOrderCompletionKind
{
    /// <summary>Die Verarbeitung wurde erfolgreich abgeschlossen.</summary>
    Completed,

    /// <summary>Die Verarbeitung ist fehlgeschlagen; der Server entscheidet über Retry oder dauerhaften Fehlerstatus.</summary>
    Failed,
}

/// <summary>Statusrückmeldung einer Softwareschmiede-Instanz zu einem reservierten SCM-Arbeitsauftrag.</summary>
/// <param name="InstanceId">Die eindeutige Instanzkennung des aktuellen Reservierungsbesitzers.</param>
/// <param name="Status">Der gemeldete grobe Verarbeitungsausgang.</param>
/// <param name="Error">Die providerneutrale Fehlerdiagnose; bei <see cref="ScmWorkOrderCompletionKind.Failed"/> erforderlich.</param>
/// <param name="ConsumerKind">Die deklarierte Consumer-Art; fehlende Werte bedeuten aus Mischstandsgründen klassisch.</param>
public sealed record ScmWorkOrderCompletionRequest(
    string InstanceId,
    ScmWorkOrderCompletionKind Status,
    string? Error,
    ScmWorkOrderConsumerKind? ConsumerKind = null);

/// <summary>Antwort auf eine Statusrückmeldung eines SCM-Arbeitsauftrags.</summary>
/// <param name="Accepted"><see langword="true"/>, wenn die Rückmeldung owner- und zustandsgebunden angenommen wurde.</param>
/// <param name="OrderStatus">Der serverseitig resultierende grobe Auftragsstatus als Text, sofern ermittelbar.</param>
/// <param name="Reason">Der maschinenlesbare Ablehnungsgrund, falls die Rückmeldung nicht angenommen wurde.</param>
public sealed record ScmWorkOrderCompletionResponse(
    bool Accepted,
    string? OrderStatus,
    string? Reason);
