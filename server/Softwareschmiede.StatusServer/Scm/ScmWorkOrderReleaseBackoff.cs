namespace Softwareschmiede.StatusServer.Scm;

/// <summary>Pro Auftrag persistierte Sperrfrist eines einzelnen freigebenden Besitzers.
/// Jede Instanz, die einen Auftrag als nicht zuständig freigibt, akkumuliert ihre eigene,
/// individuell eskalierende Sperrfrist (<see cref="BackoffUntilUtc"/> nach der Retry-Staffel
/// über <see cref="ReleaseCount"/>). Damit kann ein Round-Robin mehrerer nicht zuständiger
/// Instanzen die Sperrfristen nicht gegenseitig löschen: Jede falsche Instanz wird für sich
/// zunehmend länger ausgeschlossen, während eine zuständige Instanz — die niemals freigibt
/// und daher nie in dieser Menge erscheint — jederzeit ungedämpft zugreifen kann.
/// Der Server kennt keine Instanzregistrierung; der Besitzer ist eine client-deklarierte
/// Kennung (dokumentierte Vertrauensgrenze, siehe <c>ScmWorkOrderPullContracts</c>).</summary>
public sealed class ScmWorkOrderReleaseBackoff
{
    /// <summary>Die Auftrags-Id des zugehörigen Transportauftrags.</summary>
    public Guid WorkOrderId { get; set; }

    /// <summary>Der freigebende Besitzer (client-deklarierte Instanzkennung).</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Anzahl der Freigaben dieses Besitzers für denselben Auftrag. Sie steuert
    /// die Eskalationsstufe der individuellen Sperrfrist entlang der Retry-Staffel
    /// (30 s → 2 min → 10 min → 30 min Cap) und wird niemals automatisch zurückgesetzt —
    /// einziger Reset ist der administrative Requeue, der die Zeilen des Auftrags entfernt.</summary>
    public int ReleaseCount { get; set; }

    /// <summary>Frühester Zeitpunkt, ab dem <see cref="Owner"/> den Auftrag erneut
    /// reservieren darf. Abgelaufene Zeilen sperren nicht mehr, bleiben aber als
    /// Eskalationsgedächtnis (<see cref="ReleaseCount"/>) erhalten.</summary>
    public DateTimeOffset BackoffUntilUtc { get; set; }
}
