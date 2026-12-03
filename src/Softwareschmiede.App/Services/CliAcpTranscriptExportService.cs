using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.App.Services;

/// <summary>Exportiert den JSON-RPC-Mitschnitt einer ACP-Session als JSONL-Datei.</summary>
public interface ICliAcpTranscriptExportService
{
    /// <summary>Schreibt das ACP-Sitzungstranskript einer Aufgabe in die angegebene JSONL-Datei.</summary>
    Task ExportAcpTranscriptAsync(Guid workItemId, string targetPath, CancellationToken ct = default);

    /// <summary>Prüft, ob für die Aufgabe ein ACP-Transkript vorliegt.</summary>
    bool HasRecording(Guid workItemId);
}

/// <summary>Implementierung des ACP-Transkriptexports über den flüchtigen Mitschnitt im <see cref="AiExecutionService"/>.</summary>
public sealed class CliAcpTranscriptExportService : ICliAcpTranscriptExportService
{
    private readonly AiExecutionService _aiExecutionService;
    private readonly ILogger<CliAcpTranscriptExportService> _logger;

    /// <summary>Erstellt den Export-Service.</summary>
    public CliAcpTranscriptExportService(AiExecutionService aiExecutionService, ILogger<CliAcpTranscriptExportService> logger)
    {
        _aiExecutionService = aiExecutionService;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task ExportAcpTranscriptAsync(Guid workItemId, string targetPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        var recording = _aiExecutionService.GetAcpTranscript(workItemId)
            ?? throw new InvalidOperationException("Für diese Aufgabe liegt kein ACP-Transkript vor.");

        _logger.LogDebug("Exportiere ACP-Transkript von Aufgabe {AufgabeId} ({EntryCount} Einträge) nach {ZielPfad}.", workItemId, recording.Entries.Count, targetPath);
        var builder = new StringBuilder();
        foreach (var entry in recording.Entries)
        {
            builder.AppendLine(JsonSerializer.Serialize(new
            {
                timestampUtc = entry.TimestampUtc,
                direction = entry.Direction,
                type = entry.MethodOrType,
                payload = entry.Payload,
            }));
        }

        await File.WriteAllTextAsync(targetPath, builder.ToString(), new UTF8Encoding(false), ct);
    }

    /// <inheritdoc/>
    public bool HasRecording(Guid workItemId)
        => _aiExecutionService.GetAcpTranscript(workItemId) is not null;
}
