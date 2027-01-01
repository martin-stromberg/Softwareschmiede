using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Domain.Interfaces;

/// <summary>Optionale Fähigkeit eines SCM-Plugins, das authentifizierte Ereignis-Konto
/// selbst einer Issue-Referenz zuzuweisen. Die Operation ist zustandsbasiert idempotent:
/// Eine bereits bestehende Zuweisung desselben Kontos ist ein Erfolg ohne erneute sichtbare Änderung.</summary>
public interface IScmIssueAssignmentWriter
{
    /// <summary>Weist das authentifizierte Ereignis-Konto der angegebenen Issue-Referenz zu.</summary>
    Task<ScmResponseResult> AssignViewerToIssueAsync(ScmEventReference reference, CancellationToken ct = default);
}
