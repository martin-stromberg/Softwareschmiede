using FluentAssertions;
using Softwareschmiede.Infrastructure.Acp;

namespace Softwareschmiede.Tests.Infrastructure.Acp;

/// <summary>Unit-Tests des budgetierten ACP-Protokollmitschnitts.</summary>
public sealed class AcpTranscriptRecorderTests
{
    /// <summary>Frames werden mit Richtung, Methode und Payload in Empfangsreihenfolge snapshotsicher aufgezeichnet.</summary>
    [Fact]
    public void OnFrame_AndGetRecording_PreservesEntries()
    {
        var workItemId = Guid.NewGuid();
        var recorder = new AcpTranscriptRecorder(workItemId, "Devin CLI");
        recorder.OnFrame("out", "initialize", "{\"jsonrpc\":\"2.0\"}");
        recorder.OnFrame("in", "session/update", "{\"update\":{}}");

        var recording = recorder.GetRecording();
        recording.WorkItemId.Should().Be(workItemId);
        recording.PluginName.Should().Be("Devin CLI");
        recording.IsComplete.Should().BeTrue();
        recording.Entries.Select(e => (e.Direction, e.MethodOrType, e.Payload)).Should().Equal(
            ("out", "initialize", "{\"jsonrpc\":\"2.0\"}"),
            ("in", "session/update", "{\"update\":{}}"));
    }

    /// <summary>Bei Budgetüberschreitung bleibt das intakte Präfix erhalten und spätere Frames werden verworfen.</summary>
    [Fact]
    public void ByteBudgetExceeded_KeepsCompletePrefixOnly()
    {
        var recorder = new AcpTranscriptRecorder(Guid.NewGuid(), "Devin CLI", byteBudget: 5);
        recorder.OnFrame("out", "first", "12345");
        recorder.OnFrame("out", "second", "6");
        recorder.OnFrame("out", "third", "7");

        var recording = recorder.GetRecording();
        recording.IsComplete.Should().BeFalse();
        recording.Entries.Should().ContainSingle();
        recording.Entries[0].MethodOrType.Should().Be("first");
    }

    /// <summary>Ein einmal erzeugter Snapshot bleibt unverändert, wenn später weitere Frames oder
    /// der Endzeitpunkt ergänzt werden.</summary>
    [Fact]
    public void GetRecording_IndependentSnapshot()
    {
        var recorder = new AcpTranscriptRecorder(Guid.NewGuid(), "Devin CLI");
        recorder.OnFrame("out", "initialize", "{\"jsonrpc\":\"2.0\"}");

        var snapshot = recorder.GetRecording();
        recorder.OnFrame("in", "session/update", "{\"update\":{}}");
        recorder.Complete();

        snapshot.Entries.Should().ContainSingle();
        snapshot.Entries[0].MethodOrType.Should().Be("initialize");
        snapshot.EndUtc.Should().BeNull();
        recorder.GetRecording().Entries.Should().HaveCount(2);
        recorder.GetRecording().EndUtc.Should().NotBeNull();
    }

    /// <summary>Complete fixiert den Endzeitpunkt, ohne die Snapshot-Metadaten zu verlieren.</summary>
    [Fact]
    public void Complete_SetsEndUtc()
    {
        var recorder = new AcpTranscriptRecorder(Guid.NewGuid(), "Devin CLI");
        recorder.Complete();

        recorder.GetRecording().EndUtc.Should().NotBeNull();
    }
}
