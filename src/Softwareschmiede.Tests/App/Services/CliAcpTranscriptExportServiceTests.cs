using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.App.Services;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.App.Services;

/// <summary>Unit-Tests des JSONL-Exports für ACP-Sitzungstranskripte.</summary>
public sealed class CliAcpTranscriptExportServiceTests
{
    /// <summary>Ein registriertes Transkript wird als UTF-8-JSONL exportiert; jede Zeile trägt Zeitstempel, Richtung, Typ und Payload.</summary>
    [Fact]
    public async Task ExportAcpTranscript_WritesJsonLines()
    {
        var workItemId = Guid.NewGuid();
        using var aiService = TestAiExecutionServiceFactory.Create();
        var recorder = new AcpTranscriptRecorder(workItemId, "Devin CLI");
        recorder.OnFrame("out", "session/prompt", "{\"prompt\":[]}");
        RegisterTranscript(aiService, workItemId, recorder);
        var sut = new CliAcpTranscriptExportService(aiService, NullLogger<CliAcpTranscriptExportService>.Instance);
        var target = Path.Combine(Path.GetTempPath(), $"acp-export-{Guid.NewGuid():N}.acptranscript");

        try
        {
            await sut.ExportAcpTranscriptAsync(workItemId, target, TestContext.Current.CancellationToken);

            var lines = await File.ReadAllLinesAsync(target, TestContext.Current.CancellationToken);
            lines.Should().ContainSingle();
            using var document = JsonDocument.Parse(lines[0]);
            document.RootElement.GetProperty("direction").GetString().Should().Be("out");
            document.RootElement.GetProperty("type").GetString().Should().Be("session/prompt");
            document.RootElement.GetProperty("payload").GetString().Should().Be("{\"prompt\":[]}");
            document.RootElement.GetProperty("timestampUtc").GetDateTimeOffset().Should().BeAfter(DateTimeOffset.MinValue);
        }
        finally
        {
            if (File.Exists(target)) File.Delete(target);
        }
    }

    /// <summary>HasRecording muss positiv werden, sobald ein Mitschnitt in der Registry liegt.</summary>
    [Fact]
    public void HasRecording_ReflectsRegistry()
    {
        var workItemId = Guid.NewGuid();
        using var aiService = TestAiExecutionServiceFactory.Create();
        var sut = new CliAcpTranscriptExportService(aiService, NullLogger<CliAcpTranscriptExportService>.Instance);

        sut.HasRecording(workItemId).Should().BeFalse();
        RegisterTranscript(aiService, workItemId, new AcpTranscriptRecorder(workItemId, "Devin CLI"));

        sut.HasRecording(workItemId).Should().BeTrue();
    }

    /// <summary>Der Export muss die geplante .acptranscript-Datei als JSONL schreiben.</summary>
    [Fact]
    public async Task ExportAcpTranscript_AcpTranscriptExtension_WritesJsonl()
    {
        var workItemId = Guid.NewGuid();
        using var aiService = TestAiExecutionServiceFactory.Create();
        var recorder = new AcpTranscriptRecorder(workItemId, "Devin CLI");
        recorder.OnFrame("in", "session/update", "{\"update\":{}}");
        RegisterTranscript(aiService, workItemId, recorder);
        var sut = new CliAcpTranscriptExportService(aiService, NullLogger<CliAcpTranscriptExportService>.Instance);
        var target = Path.Combine(Path.GetTempPath(), $"acp-export-{Guid.NewGuid():N}.acptranscript");

        try
        {
            await sut.ExportAcpTranscriptAsync(workItemId, target, TestContext.Current.CancellationToken);

            Path.GetExtension(target).Should().Be(".acptranscript");
            var lines = await File.ReadAllLinesAsync(target, TestContext.Current.CancellationToken);
            lines.Should().ContainSingle();
            using var document = JsonDocument.Parse(lines[0]);
            document.RootElement.GetProperty("type").GetString().Should().Be("session/update");
        }
        finally
        {
            if (File.Exists(target)) File.Delete(target);
        }
    }

    /// <summary>HasRecording spiegelt die flüchtige Registry und ein fehlender Mitschnitt ist ein sichtbarer Fehler.</summary>
    [Fact]
    public async Task MissingRecording_IsReported()
    {
        using var aiService = TestAiExecutionServiceFactory.Create();
        var sut = new CliAcpTranscriptExportService(aiService, NullLogger<CliAcpTranscriptExportService>.Instance);
        var workItemId = Guid.NewGuid();

        sut.HasRecording(workItemId).Should().BeFalse();
        var act = () => sut.ExportAcpTranscriptAsync(workItemId, Path.Combine(Path.GetTempPath(), "missing.jsonl"), TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*kein ACP-Transkript*");
    }

    private static void RegisterTranscript(Softwareschmiede.Application.Services.AiExecutionService service, Guid workItemId, AcpTranscriptRecorder recorder)
    {
        var field = typeof(Softwareschmiede.Application.Services.AiExecutionService).GetField("_acpTranscripts", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException("_acpTranscripts");
        ((ConcurrentDictionary<Guid, AcpTranscriptRecorder>)field.GetValue(service)!)[workItemId] = recorder;
    }
}
