using System.Text.Json.Nodes;

namespace Softwareschmiede.Infrastructure.Orchestration.Mcp;

/// <summary>Erzeugt und prüft das einheitliche Ergebnisformat des internen MCP-Werkzeugvertrags.</summary>
internal static class McpToolResults
{
    /// <summary>Erzeugt ein erfolgreiches Ergebnis mit zusätzlichen Feldern.</summary>
    public static JsonObject Success(Action<JsonObject>? configure = null)
    {
        var result = new JsonObject { ["ok"] = true };
        configure?.Invoke(result);
        return result;
    }

    /// <summary>Erzeugt ein fachliches Fehlerergebnis im verbindlichen Format.</summary>
    public static JsonObject Error(string code, string message, bool retryable = false, JsonObject? details = null)
    {
        var error = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
            ["retryable"] = retryable,
        };
        if (details is not null)
        {
            error["details"] = details;
        }

        return new JsonObject
        {
            ["ok"] = false,
            ["error"] = error,
        };
    }

    /// <summary>Liefert den Fehlercode eines Ergebnisses, sofern es ein Fehler ist.</summary>
    public static string? GetErrorCode(JsonObject result)
        => result["ok"]?.GetValue<bool>() == false
            ? result["error"]?["code"]?.GetValue<string>()
            : null;

    /// <summary>Serialisiert ein Ergebnis kompakt.</summary>
    public static string Serialize(JsonObject result) => result.ToJsonString();
}
