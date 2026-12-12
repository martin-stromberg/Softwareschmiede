using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Idempotenzschicht für ACP-Updates, die nach `session/load` erneut als historischer Replay eintreffen.</summary>
public sealed class AcpReplayIdempotencyProcessor
{
    private readonly HashSet<string> _effectFingerprints = new(StringComparer.Ordinal);

    /// <summary>Verarbeitet ein Update und entscheidet, ob seine Wirkung angewendet werden darf.</summary>
    /// <param name="rawUpdate">Vollständige Nutzlast des `sessionUpdate`-Objekts.</param>
    /// <param name="isReplay"><c>true</c>, wenn die Host-Seite das Update dem Antwortfenster eines `session/load` zuordnet.</param>
    /// <returns>Entscheid inklusive stabilem Fingerabdruck.</returns>
    public AcpReplayProcessingResult Process(JsonElement rawUpdate, bool isReplay)
    {
        var fingerprint = Fingerprint(rawUpdate);
        if (!isReplay)
        {
            // Live-Lieferungen sind fachlich neue Wirkungen. Sie werden trotzdem registriert, damit
            // ein späterer Load-Replay derselben Nutzlast keine zweite Wirkung auslösen kann.
            _effectFingerprints.Add(fingerprint);
            return new AcpReplayProcessingResult(false, false, true, fingerprint);
        }

        var firstReplayObservation = _effectFingerprints.Add(fingerprint);
        return new AcpReplayProcessingResult(true, !firstReplayObservation, firstReplayObservation, fingerprint);
    }

    private static string Fingerprint(JsonElement rawUpdate)
    {
        // Ein Load-Replay ist nicht zwingend byteidentisch zur ursprünglichen Live-NDJSON-Nutzlast:
        // Agenten können Eigenschaften neu ordnen oder transport-/darstellungsnahe Felder ergänzen.
        // Für die Wirkungs-Idempotenz zählen deshalb stabile fachliche Korrelationsschlüssel.
        var kind = GetString(rawUpdate, "sessionUpdate") ?? GetString(rawUpdate, "type") ?? string.Empty;
        var semantic = kind switch
        {
            "tool_call" or "tool_call_update" => string.Join('|',
                kind,
                GetString(rawUpdate, "toolCallId") ?? string.Empty,
                GetString(rawUpdate, "status") ?? string.Empty),
            "agent_message_chunk" or "user_message_chunk" or "agent_thought_chunk" => string.Join('|',
                kind,
                GetText(rawUpdate)),
            _ => CanonicalJson(rawUpdate),
        };
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(semantic));
        return Convert.ToHexString(bytes);
    }

    private static string? GetString(JsonElement element, string propertyName)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out var property)
            && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static string GetText(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("content", out var content))
        {
            if (content.ValueKind == JsonValueKind.String)
                return content.GetString() ?? string.Empty;
            if (content.ValueKind == JsonValueKind.Object && content.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                return text.GetString() ?? string.Empty;
        }
        return GetString(element, "text") ?? string.Empty;
    }

    private static string CanonicalJson(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteCanonical(element, writer);
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteCanonical(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(property.Value, writer);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                    WriteCanonical(item, writer);
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }
}
