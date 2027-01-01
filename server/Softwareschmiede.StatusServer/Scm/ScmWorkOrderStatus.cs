namespace Softwareschmiede.StatusServer.Scm;

/// <summary>Grobe Transport- und Puffersemantik eines SCM-Arbeitsauftrags. Diese
/// Zustände bilden bewusst nicht die feineren app-internen Verarbeitungszustände ab.</summary>
public enum ScmWorkOrderStatus
{
    /// <summary>Der Auftrag ist frei und kann bei Fälligkeit reserviert werden.</summary>
    Pending,

    /// <summary>Der Auftrag ist reserviert bzw. in Bearbeitung.</summary>
    Running,

    /// <summary>Die bearbeitende Softwareschmiede hat eine erfolgreiche Endmeldung übermittelt.</summary>
    Completed,

    /// <summary>Die Verarbeitung ist nach der begrenzten Maximalversuchszahl dauerhaft fehlgeschlagen.</summary>
    Failed,
}
