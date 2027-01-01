using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Tests.Helpers;

/// <summary>Deterministischer Test-Recorder für fachliche Aktivitätsaufrufe der Prompt-Schichten.</summary>
public sealed class FakeWorkItemActivityRecorder : IWorkItemActivityRecorder
{
    private readonly object _sync = new();
    private readonly List<Guid> _recordedWorkItemIds = [];

    /// <summary>Optionaler Hook für kontrollierte Fehler oder Verzögerungen.</summary>
    public Func<Guid, Task>? OnRecordAsync { get; set; }

    /// <summary>Alle bisher aufgezeichneten Aufgaben-IDs in Aufrufreihenfolge.</summary>
    public IReadOnlyList<Guid> RecordedWorkItemIds
    {
        get
        {
            lock (_sync)
                return _recordedWorkItemIds.ToArray();
        }
    }

    /// <summary>Anzahl der bisherigen Aufzeichnungsaufrufe.</summary>
    public int Count
    {
        get
        {
            lock (_sync)
                return _recordedWorkItemIds.Count;
        }
    }

    /// <inheritdoc/>
    public async Task RecordPromptHandoverAsync(Guid workItemId)
    {
        lock (_sync)
            _recordedWorkItemIds.Add(workItemId);

        if (OnRecordAsync is not null)
            await OnRecordAsync(workItemId);
    }
}
