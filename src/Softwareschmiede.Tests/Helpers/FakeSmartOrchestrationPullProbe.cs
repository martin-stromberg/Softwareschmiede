using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Tests.Helpers;

/// <summary>Steuerbare Testversion des Probe-Abrufs der Abholfähigkeit der smarten
/// Orchestrierung: Das Ergebnis wird vorgegeben, die Zahl der Aufrufe ist nachprüfbar.</summary>
public sealed class FakeSmartOrchestrationPullProbe : ISmartOrchestrationPullProbe
{
    /// <summary>Das bei jedem Aufruf gelieferte Ergebnis; standardmäßig erfolgreich.</summary>
    public SmartOrchestrationPullProbeResult Result { get; set; } = SmartOrchestrationPullProbeResult.Successful;

    /// <summary>Die Zahl der bisherigen Probe-Aufrufe.</summary>
    public int CallCount { get; private set; }

    /// <inheritdoc/>
    public Task<SmartOrchestrationPullProbeResult> ProbeAsync(CancellationToken ct = default)
    {
        CallCount++;
        return Task.FromResult(Result);
    }
}
