using System.Text;
using System.Text.Json;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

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
            "current_mode_update" => ("notice", "Der Agentenmodus wurde aktualisiert."),
            "host_permission_decision" when update.IsHostGenerated => MapHostPermissionDecision(update.RawUpdate),
            _ => null,
        };
    }

    private static (string, string)? MapHostPermissionDecision(JsonElement update)
    {
        var title = GetString(update, "title") ?? GetString(update, "toolCallId") ?? "Agentenaktion";
        var decision = GetString(update, "decision");
        if (string.Equals(decision, "granted", StringComparison.Ordinal))
        {
            var option = GetString(update, "optionName") ?? GetString(update, "optionId") ?? "gewählte Option";
            return ("notice", Sanitize($"Berechtigung automatisch erteilt: {title} — {option}."));
        }

        return ("notice", Sanitize($"Berechtigungsanfrage automatisch abgebrochen: {title} — keine Gewähren-Option erkennbar."));
    }

    private static (string, string)? MapText(string entryType, JsonElement update)
    {
        var text = GetNestedString(update, "content", "text") ?? GetString(update, "text");
        return string.IsNullOrWhiteSpace(text) ? null : (entryType, Sanitize(text));
    }

    private static (string, string)? MapToolCall(JsonElement update, bool isUpdate)
    {
        var title = GetString(update, "title")
            ?? GetString(update, "name")
            ?? GetString(update, "toolName")
            ?? GetString(update, "toolCallId")
            ?? "unbenanntes Werkzeug";
        var status = GetString(update, "status");
        var text = isUpdate
            ? $"Werkzeugstatus aktualisiert: {title}"
            : $"Werkzeugaufruf: {title}";
        if (!string.IsNullOrWhiteSpace(status))
            text += $" — {TranslateStatus(status)}";
        return ("tool", Sanitize(text));
    }

    private static (string, string)? MapPlan(JsonElement update)
    {
        if (!update.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return ("plan", "Der Agent hat einen Plan aktualisiert.");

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

        return ("plan", Sanitize(builder.ToString()));
    }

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
    private static string Sanitize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character is '\r' or '\n' or '\t' || !char.IsControl(character))
                builder.Append(character);
        }

        return builder.ToString().Trim();
    }
}
