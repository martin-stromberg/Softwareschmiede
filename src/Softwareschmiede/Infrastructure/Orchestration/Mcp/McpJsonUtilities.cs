using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Softwareschmiede.Infrastructure.Orchestration.Mcp;

/// <summary>JSON-Hilfsfunktionen der internen MCP-Protokollschranke.</summary>
internal static class McpJsonUtilities
{
    /// <summary>Verbindliche maximale JSON-Tiefe vertraglicher Requests.</summary>
    public const int MaximumJsonDepth = 16;

    /// <summary>Verbindliche maximale Größe eines Tool-Requests oder -Responses in Bytes (1 MiB).</summary>
    public const int MaximumToolPayloadBytes = 1024 * 1024;

    /// <summary>Verbindliche maximale UTF-8-Größe eines Prompttexts (64 KiB).</summary>
    public const int MaximumPromptUtf8Bytes = 64 * 1024;

    /// <summary>Verbindliche maximale Länge externer Idempotenz-/Korrelationskennungen.</summary>
    public const int MaximumIdentifierLength = 128;

    /// <summary>Ermittelt die maximale Objekt-/Array-Tiefe eines JSON-Elements; Skalarwerte zählen als Ebene 1.</summary>
    public static int GetDepth(JsonElement element)
    {
        var depth = 1;
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    depth = Math.Max(depth, 1 + GetDepth(property.Value));
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    depth = Math.Max(depth, 1 + GetDepth(item));
                }
                break;
        }

        return depth;
    }

    /// <summary>Erzeugt eine kanonische JSON-Darstellung mit ordinal sortierten Objekt-Properties.</summary>
    public static string Canonicalize(JsonElement element)
    {
        var builder = new StringBuilder();
        WriteCanonical(element, builder);
        return builder.ToString();
    }

    private static void WriteCanonical(JsonElement element, StringBuilder builder)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                builder.Append('{');
                var first = true;
                foreach (var property in element.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    if (!first) builder.Append(',');
                    first = false;
                    builder.Append(JsonSerializer.Serialize(property.Name));
                    builder.Append(':');
                    WriteCanonical(property.Value, builder);
                }
                builder.Append('}');
                break;
            case JsonValueKind.Array:
                builder.Append('[');
                var firstItem = true;
                foreach (var item in element.EnumerateArray())
                {
                    if (!firstItem) builder.Append(',');
                    firstItem = false;
                    WriteCanonical(item, builder);
                }
                builder.Append(']');
                break;
            case JsonValueKind.String:
                builder.Append(JsonSerializer.Serialize(element.GetString()));
                break;
            case JsonValueKind.Number:
                builder.Append(element.GetRawText());
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                builder.Append("null");
                break;
        }
    }

    /// <summary>Erzeugt eine kanonische Darstellung eines <see cref="JsonNode"/> über eine losgelöste JsonElement-Rundreise.</summary>
    public static string Canonicalize(JsonNode node)
    {
        using var document = JsonDocument.Parse(node.ToJsonString());
        return Canonicalize(document.RootElement);
    }

    /// <summary>Kanonische Darstellung eines Argumentobjekts, optional ohne Bestätigungs-/Idempotenzfelder,
    /// damit Bestätigungsnutzlast und erneuter Aufruf vergleichbar bleiben.</summary>
    public static string Canonicalize(JsonObject arguments, bool excludeConfirmFields)
    {
        if (!excludeConfirmFields)
        {
            return Canonicalize((JsonNode)arguments);
        }

        var copy = new JsonObject();
        foreach (var property in arguments)
        {
            if (property.Key is "confirm" or "confirmationId" or "requestId")
            {
                continue;
            }

            copy[property.Key] = property.Value?.DeepClone();
        }

        return Canonicalize((JsonNode)copy);
    }

    /// <summary>UTF-8-Bytegröße eines Strings.</summary>
    public static int Utf8ByteCount(string value) => Encoding.UTF8.GetByteCount(value);

    /// <summary>Deserialisiert ein JSON-Objekt als tief kopierbaren <see cref="JsonObject"/>.</summary>
    public static JsonObject ParseObject(string json)
        => JsonNode.Parse(json) as JsonObject
           ?? throw new InvalidOperationException("Das gespeicherte MCP-Ergebnis ist kein JSON-Objekt.");

    /// <summary>Wandelt ein <see cref="JsonElement"/> in einen losgelösten <see cref="JsonNode"/> um.</summary>
    public static JsonNode? ToNode(JsonElement element)
        => element.ValueKind is JsonValueKind.Undefined ? null : JsonNode.Parse(element.GetRawText());

    /// <summary>Entfernt in einer Kopie sicherheitsrelevante Felder und maskiert bekannte Geheimniswerte.</summary>
    public static JsonNode? Redact(JsonNode? node, IReadOnlyCollection<string> secretValues)
    {
        if (node is null) return null;
        var copy = JsonNode.Parse(node.ToJsonString())
            ?? throw new InvalidOperationException("Die serialisierte Kopie ist nicht erneut parsebar.");
        RedactInPlace(copy, secretValues, null);
        return copy;
    }

    private static void RedactInPlace(JsonNode node, IReadOnlyCollection<string> secretValues, string? propertyName)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var property in obj.ToArray())
                {
                    if (IsSensitiveName(property.Key))
                    {
                        obj[property.Key] = "***REDACTED***";
                        continue;
                    }

                    if (property.Value is not null)
                    {
                        RedactInPlace(property.Value, secretValues, property.Key);
                    }
                }
                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    if (item is not null) RedactInPlace(item, secretValues, propertyName);
                }
                break;
            case JsonValue value:
                if (value.TryGetValue<string>(out var text))
                {
                    var redacted = text;
                    foreach (var secret in secretValues.Where(x => !string.IsNullOrEmpty(x)))
                    {
                        redacted = redacted.Replace(secret, "***REDACTED***", StringComparison.Ordinal);
                    }

                    if (IsSensitiveName(propertyName) && redacted.Length > 0)
                    {
                        redacted = "***REDACTED***";
                    }

                    if (!string.Equals(redacted, text, StringComparison.Ordinal))
                    {
                        value.ReplaceWith(redacted);
                    }
                }
                break;
        }
    }

    private static bool IsSensitiveName(string? name)
        => name is not null
           && (name.Contains("token", StringComparison.OrdinalIgnoreCase)
               || name.Contains("authorization", StringComparison.OrdinalIgnoreCase)
               || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
               || name.Contains("password", StringComparison.OrdinalIgnoreCase)
               || name.Contains("credential", StringComparison.OrdinalIgnoreCase));
}
