using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.StatusServer.Scm;

/// <summary>SCM-neutrale Eingabe zur Erzeugung eines Transport-Arbeitsauftrags aus
/// einer bereits vollständig transformierten generischen SCM-Beobachtung.</summary>
/// <param name="ProviderInstallationKey">Opaque provider- und instanzenbezogene Installationsidentität.</param>
/// <param name="EventType">SCM-neutrales logisches Ereignistyp-Kennzeichen.</param>
/// <param name="ReferenceNodeId">Stabile providerseitige Objekt-Id der Ursprungsreferenz.</param>
/// <param name="Observation">Vollständige generische Beobachtung des Ereignisinhalts.</param>
/// <param name="SourceDeliveryKey">Opaque Kennung des Eingangsbelegs zu Diagnosezwecken.</param>
/// <param name="ConsumerKind">Die Consumer-Art des zu erzeugenden Transportauftrags.</param>
public sealed record ScmWorkOrderInput(
    string ProviderInstallationKey,
    string EventType,
    string ReferenceNodeId,
    ScmEventObservation Observation,
    string? SourceDeliveryKey,
    ScmWorkOrderConsumerKind ConsumerKind = ScmWorkOrderConsumerKind.Classic);
