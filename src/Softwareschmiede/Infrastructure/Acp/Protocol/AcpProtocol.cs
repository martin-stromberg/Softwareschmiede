using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Acp.Protocol;

internal static class AcpProtocol
{
    internal const int SupportedProtocolVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static AcpInitializeRequest InitializeParams() => new(
        SupportedProtocolVersion,
        new AcpClientCapabilities(),
        new AcpClientInfo("Softwareschmiede", "1.0.0"));

    internal static AcpSessionNewRequest SessionNewParams(string workingDirectory) => new(
        workingDirectory,
        Array.Empty<object>());

    internal static AcpSessionLoadRequest SessionLoadParams(string sessionId, string workingDirectory) => new(
        sessionId,
        workingDirectory,
        Array.Empty<object>());

    internal static AcpSessionPromptRequest SessionPromptParams(string sessionId, string prompt) => new(
        sessionId,
        [new AcpPromptContentBlock("text", prompt)]);

    internal static AcpSessionCancelNotification SessionCancelParams(string sessionId) => new(sessionId);

    internal static AcpSessionSetModeRequest SessionSetModeParams(string sessionId, string modeId) => new(sessionId, modeId);

    internal static AcpAuthenticateRequest AuthenticateParams(string methodId) => new(methodId);

    internal static AcpRequestPermissionResult PermissionSelectedOutcome(string optionId) => new(
        new AcpPermissionOutcome("selected", optionId));

    internal static AcpRequestPermissionResult PermissionCancelledOutcome() => new(
        new AcpPermissionOutcome("cancelled"));

    internal static bool TryDeserialize<T>(JsonElement element, out T? value)
    {
        value = default;
        if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return false;
        try
        {
            value = JsonSerializer.Deserialize<T>(element.GetRawText(), JsonOptions);
            return value is not null;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    internal static string? GetString(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String)
                return property.GetString();
        }
        return null;
    }

    internal static bool GetBoolean(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.True;

    internal static JsonElement Clone(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Undefined)
            return default;
        using var document = JsonDocument.Parse(element.GetRawText());
        return document.RootElement.Clone();
    }
}
