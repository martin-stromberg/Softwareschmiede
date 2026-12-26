using System.Text;
using System.Text.Json;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Kuratierte Abbildung eines beobachteten ACP-Updates für den durable
/// Orchestrierungsverlauf. Zusätzlich zur sichtbaren Darstellung trägt das Ergebnis die
/// Konsolidierungs- und Korrelationsmerkmale, die der Persistenzpfad für zusammenhängende
/// Nachrichten und Werkzeugvorgänge benötigt.</summary>
/// <param name="EntryType">Stabile Verlaufsart.</param>
/// <param name="Text">Endanwender-lesbarer, geheimnisfreier Text.</param>
/// <param name="CorrelationId">Belastbare fachliche Korrelation (z. B. ToolCall-ID), falls vorhanden.</param>
/// <param name="IsStreamingChunk">Ob das Update ein Transportfragment einer Textnachricht ist.</param>
/// <param name="IsToolOperation">Ob das Update zu einem korrelierbaren Werkzeugvorgang gehört.</param>
/// <param name="IsToolUpdate">Ob das Update eine Fortschreibung eines Werkzeugvorgangs ist.</param>
public sealed record ProjectOrchestrationTranscriptUpdateMapping(
    string EntryType,
    string Text,
    string? CorrelationId = null,
    bool IsStreamingChunk = false,
    bool IsToolOperation = false,
    bool IsToolUpdate = false);

/// <summary>Bildet rohe ACP-Session-Updates auf kuratierte, endanwender-lesbare und
/// geheimnisfreie Verlaufsdarstellungen ab. Die Rohnutzlast wird bewusst nicht persistiert:
/// Werkzeugargumente/-ergebnisse können vertrauliche fachliche Inhalte enthalten und sind für
/// die Session-Einsicht nicht erforderlich; Audit und Ereignisspeicher bleiben die jeweils
/// zuständigen detaillierten Quellen.</summary>
public static class ProjectOrchestrationTranscriptMapper
{
    /// <summary>Erzeugt die Verlaufsdarstellung eines Updates.</summary>
    /// <returns>Ein Tupel aus Verlaufsart und Text oder <see langword="null"/>, wenn das Update
    /// nicht angezeigt werden soll (z. B. transportbedingte Benutzer-Echos oder Replays).</returns>
    public static (string EntryType, string Text)? Map(OrchestratedAcpUpdateObservation update)
    {
        var mapped = MapDetailed(update);
        return mapped is null ? null : (mapped.EntryType, mapped.Text);
    }

    /// <summary>Erzeugt die vollständige kuratierte Verlaufsabbildung eines Updates inklusive
    /// der Konsolidierungsmerkmale für den durable Persistenzpfad.</summary>
    public static ProjectOrchestrationTranscriptUpdateMapping? MapDetailed(OrchestratedAcpUpdateObservation update)
    {
        if (update.IsReplay)
            return null;

        return update.Kind switch
        {
            "agent_message_chunk" => MapText("agent", update.RawUpdate),
            "agent_thought_chunk" => MapText("thought", update.RawUpdate),
            "tool_call" => MapToolCall(update.RawUpdate, false),
            "tool_call_update" => MapToolCall(update.RawUpdate, true),
            "plan" => MapPlan(update.RawUpdate),
            "user_message_chunk" => null,
            "current_mode_update" => new ProjectOrchestrationTranscriptUpdateMapping("notice", "Der Agentenmodus wurde aktualisiert."),
            "host_permission_decision" when update.IsHostGenerated => MapHostPermissionDecision(update.RawUpdate),
            _ => null,
        };
    }

    private static ProjectOrchestrationTranscriptUpdateMapping? MapHostPermissionDecision(JsonElement update)
    {
        var title = GetString(update, "title") ?? GetString(update, "toolCallId") ?? "Agentenaktion";
        var decision = GetString(update, "decision");
        var correlationId = GetToolCallId(update);
        if (string.Equals(decision, "granted", StringComparison.Ordinal))
        {
            var option = GetString(update, "optionName") ?? GetString(update, "optionId") ?? "gewählte Option";
            return new ProjectOrchestrationTranscriptUpdateMapping(
                "notice",
                Sanitize($"Berechtigung automatisch erteilt: {title} — {option}."),
                correlationId);
        }

        return new ProjectOrchestrationTranscriptUpdateMapping(
            "notice",
            Sanitize($"Berechtigungsanfrage automatisch abgebrochen: {title} — keine Gewähren-Option erkennbar."),
            correlationId);
    }

    private static ProjectOrchestrationTranscriptUpdateMapping? MapText(string entryType, JsonElement update)
    {
        var text = GetNestedString(update, "content", "text") ?? GetString(update, "text");
        // Auch ein rein whitespace-haltiges Transportfragment ist fachlich relevant: Es kann
        // genau das Leerzeichen oder den Zeilenumbruch zwischen zwei benachbarten Inhaltsfragmenten
        // tragen. Erst die Konsolidierung entscheidet über die sichtbare Gesamtnachricht.
        return string.IsNullOrEmpty(text)
            ? null
            : new ProjectOrchestrationTranscriptUpdateMapping(entryType, Sanitize(text, preserveBoundaryWhitespace: true), IsStreamingChunk: true);
    }

    private static ProjectOrchestrationTranscriptUpdateMapping? MapToolCall(JsonElement update, bool isUpdate)
    {
        var title = GetString(update, "title")
            ?? GetString(update, "name")
            ?? GetString(update, "toolName")
            ?? GetString(update, "toolCallId")
            ?? GetString(update, "id")
            ?? "unbenanntes Werkzeug";
        var status = GetString(update, "status");
        var text = isUpdate
            ? $"Werkzeugstatus aktualisiert: {title}"
            : $"Werkzeugaufruf: {title}";
        if (!string.IsNullOrWhiteSpace(status))
            text += $" — {TranslateStatus(status)}";
        return new ProjectOrchestrationTranscriptUpdateMapping(
            "tool",
            Sanitize(text),
            GetToolCallId(update),
            IsToolOperation: true,
            IsToolUpdate: isUpdate);
    }

    private static ProjectOrchestrationTranscriptUpdateMapping? MapPlan(JsonElement update)
    {
        if (!update.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return new ProjectOrchestrationTranscriptUpdateMapping("plan", "Der Agent hat einen Plan aktualisiert.");

        var builder = new StringBuilder("Plan des Agenten:");
        var index = 1;
        foreach (var entry in entries.EnumerateArray())
        {
            var content = GetString(entry, "content") ?? GetString(entry, "title");
            if (string.IsNullOrWhiteSpace(content))
                continue;
            var status = GetString(entry, "status");
            builder.AppendLine();
            builder.Append(index++).Append(". ").Append(content);
            if (!string.IsNullOrWhiteSpace(status))
                builder.Append(" (").Append(TranslateStatus(status)).Append(')');
        }

        return new ProjectOrchestrationTranscriptUpdateMapping("plan", Sanitize(builder.ToString()));
    }

    private static string? GetToolCallId(JsonElement update)
        => GetString(update, "toolCallId") ?? GetString(update, "id");

    private static string? GetNestedString(JsonElement element, string objectName, string propertyName)
    {
        if (!element.TryGetProperty(objectName, out var container) || container.ValueKind != JsonValueKind.Object)
            return null;
        return GetString(container, propertyName);
    }

    private static string? GetString(JsonElement element, string propertyName)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out var property)
            && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;

    private static string TranslateStatus(string status) => status switch
    {
        "pending" => "wartet",
        "in_progress" or "running" => "läuft",
        "completed" => "abgeschlossen",
        "failed" => "fehlgeschlagen",
        "cancelled" or "canceled" => "abgebrochen",
        _ => status,
    };

    /// <summary>Entfernt Steuerzeichen, die die Darstellung oder Protokollstruktur beschädigen
    /// könnten. Die eigentliche Geheimnisfreiheit entsteht dadurch, dass keine Rohparameter,
    /// Authorization-Header oder Tokenmaterialien in diese Kuratierung gelangen.</summary>
    private static string Sanitize(string text, bool preserveBoundaryWhitespace = false)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character is '\r' or '\n' or '\t' || !char.IsControl(character))
                builder.Append(character);
        }

        var sanitized = builder.ToString();
        return preserveBoundaryWhitespace ? sanitized : sanitized.Trim();
    }
}
