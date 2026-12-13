namespace Softwareschmiede.StatusServer.Data;

/// <summary>Historische Erkennungsquellen eines Repositories im Katalog.
/// Die Flags werden OR-verknüpft und bedeuten „über mindestens eine dieser Quellen
/// jemals eindeutig erkannt“, nicht „aktuell weiterhin von dieser Quelle getragen“.</summary>
[Flags]
public enum RepositoryDiscoverySource
{
    /// <summary>Keine bekannte Quelle.</summary>
    None = 0,

    /// <summary>Statisch konfiguriert über <c>GitHub:Repositories</c>.</summary>
    Configured = 1,

    /// <summary>Automatisch über die GitHub-Discovery erkannt.</summary>
    AutoDiscovered = 2,

    /// <summary>Über eine GitHub-App-Installation erkannt.</summary>
    AppInstallation = 4,

    /// <summary>Über ein signaturvalidiertes Webhook-Ereignis erkannt.</summary>
    Webhook = 8,

    /// <summary>Über ein SCM-Ereignis bzw. einen SCM-Arbeitsauftrag erkannt.</summary>
    ScmEvent = 16,

    /// <summary>Über einen eindeutigen App-Snapshot der Desktop-App erkannt.</summary>
    AppSnapshot = 32,
}
