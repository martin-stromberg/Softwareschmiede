using System.Text.Json;
using System.Text.Json.Serialization;

namespace Softwareschmiede.Infrastructure.Acp.Protocol;

/// <summary>Initialisierungs-Request des ACP-Clients.</summary>
internal sealed record AcpInitializeRequest(int ProtocolVersion, AcpClientCapabilities ClientCapabilities, AcpClientInfo ClientInfo);

/// <summary>Client-Capabilities für den initialize-Handshake. Der ACP-Modus deklariert bewusst keine fs-/terminal-Methoden.</summary>
internal sealed record AcpClientCapabilities;

/// <summary>Client-Identität im initialize-Handshake.</summary>
internal sealed record AcpClientInfo(string Name, string Version);

/// <summary>Agentenidentität aus der initialize-Antwort.</summary>
internal sealed record AcpAgentInfo(string? Name, string? Title, string? Version)
{
    /// <summary>Anzeigename unabhängig vom agentseitig verwendeten Feldnamen.</summary>
    public string? EffectiveName => Name ?? Title;
}

/// <summary>Agent-Capabilities aus der initialize-Antwort.</summary>
internal sealed record AcpAgentCapabilities(bool LoadSession);

/// <summary>Authentifizierungsmethode aus der initialize-Antwort.</summary>
internal sealed record AcpAuthMethod(string? Id, string? MethodId, string? AuthMethodId, string? Type = null)
{
    /// <summary>Erste nicht-leere bekannte Methoden-ID.</summary>
    public string? EffectiveId => Id ?? MethodId ?? AuthMethodId;

    /// <summary>Gibt an, ob die Methode den protokollgesteuerten authenticate-Flow verwendet.</summary>
    public bool IsProtocolDriven => string.IsNullOrWhiteSpace(Type) || string.Equals(Type, "agent", StringComparison.Ordinal);
}

/// <summary>Antwort des initialize-Handshakes.</summary>
internal sealed record AcpInitializeResult(
    int ProtocolVersion,
    AcpAgentInfo? AgentInfo,
    AcpAgentCapabilities? AgentCapabilities,
    AcpAuthMethod[]? AuthMethods);

/// <summary>authenticate-Request.</summary>
internal sealed record AcpAuthenticateRequest(string MethodId);

/// <summary>authenticate-Result (aktuell ohne ausgewertete Felder).</summary>
internal sealed record AcpAuthenticateResult;

/// <summary>session/new-Request.</summary>
internal sealed record AcpSessionNewRequest(string Cwd, object[] McpServers);

/// <summary>session/load-Request.</summary>
internal sealed record AcpSessionLoadRequest(string SessionId, string Cwd, object[] McpServers);

/// <summary>Ergebnis von session/new oder session/load.</summary>
internal sealed record AcpSessionCreateResult(string? SessionId, string? Id, AcpSessionModeState? Modes)
{
    /// <summary>Session-ID unabhängig vom vom Agenten verwendeten Feldnamen.</summary>
    public string? EffectiveSessionId => SessionId ?? Id;
}

/// <summary>Mode-Zustand einer ACP-Session.</summary>
internal sealed record AcpSessionModeState(string? CurrentModeId, AcpSessionMode[]? AvailableModes);

/// <summary>Ein vom Agenten angebotener Session-Modus.</summary>
internal sealed record AcpSessionMode(string? Id, string? Name, string? Description);

/// <summary>session/set_mode-Request.</summary>
internal sealed record AcpSessionSetModeRequest(string SessionId, string ModeId);

/// <summary>Text-Content-Block eines session/prompt-Requests.</summary>
internal sealed record AcpPromptContentBlock(string Type, string Text);

/// <summary>session/prompt-Request.</summary>
internal sealed record AcpSessionPromptRequest(string SessionId, AcpPromptContentBlock[] Prompt);

/// <summary>session/prompt-Result.</summary>
internal sealed record AcpSessionPromptResult(string? StopReason);

/// <summary>session/cancel-Notification.</summary>
internal sealed record AcpSessionCancelNotification(string SessionId);

/// <summary>Wrapper einer session/update-Notification.</summary>
internal sealed record AcpSessionUpdateNotification(string? SessionId, JsonElement Update);

/// <summary>Basis für diskriminierte session/update-Nutzlasten.</summary>
internal abstract record AcpSessionUpdateDto(string SessionUpdate);

/// <summary>Gemeinsame typed Projektion der drei ACP-Textchunk-Updates.</summary>
internal interface IAcpTextChunkUpdate
{
    /// <summary>Direkter Text der Nutzlast.</summary>
    string? Text { get; }

    /// <summary>Strukturierter Content-Block der Nutzlast.</summary>
    JsonElement Content { get; }
}

/// <summary>Textchunk der Agentenantwort.</summary>
internal sealed record AcpAgentMessageChunkUpdate(string? Text, JsonElement Content)
    : AcpSessionUpdateDto("agent_message_chunk"), IAcpTextChunkUpdate;

/// <summary>Textchunk einer Denkspur.</summary>
internal sealed record AcpAgentThoughtChunkUpdate(string? Text, JsonElement Content)
    : AcpSessionUpdateDto("agent_thought_chunk"), IAcpTextChunkUpdate;

/// <summary>Textchunk einer Benutzernachricht.</summary>
internal sealed record AcpUserMessageChunkUpdate(string? Text, JsonElement Content)
    : AcpSessionUpdateDto("user_message_chunk"), IAcpTextChunkUpdate;

/// <summary>Tool-Call-Start oder -Update.</summary>
internal sealed record AcpToolCallUpdateDto(string? ToolCallId, string? Id, string? Title, string? Name, string? Status, string? Kind)
    : AcpSessionUpdateDto("tool_call_update")
{
    /// <summary>Tool-Call-ID unabhängig vom Feldnamen.</summary>
    public string? EffectiveToolCallId => ToolCallId ?? Id;

    /// <summary>Titel unabhängig vom Feldnamen.</summary>
    public string? EffectiveTitle => Title ?? Name;
}

/// <summary>Planeintrag des ACP-Protokolls.</summary>
internal sealed record AcpPlanEntryDto(string? Content, string? Text, string? Title, string? Priority, string? Status)
{
    /// <summary>Anzeigetext unabhängig vom Feldnamen.</summary>
    public string? EffectiveContent => Content ?? Text ?? Title;
}

/// <summary>Planaktualisierung.</summary>
internal sealed record AcpPlanUpdateDto(AcpPlanEntryDto[] Entries)
    : AcpSessionUpdateDto("plan");

/// <summary>Aktualisierung des aktiven Agentenmodus.</summary>
internal sealed record AcpCurrentModeUpdateDto(string? CurrentModeId, string? ModeId, string? Mode)
    : AcpSessionUpdateDto("current_mode_update")
{
    /// <summary>Modus-ID unabhängig vom Feldnamen.</summary>
    public string? EffectiveModeId => CurrentModeId ?? ModeId ?? Mode;
}

/// <summary>Tool-Kontext einer Berechtigungsanfrage.</summary>
internal sealed record AcpPermissionToolCallDto(string? ToolCallId, string? Id, string? Title, string? Name)
{
    /// <summary>Tool-Call-ID unabhängig vom Feldnamen.</summary>
    public string? EffectiveToolCallId => ToolCallId ?? Id;

    /// <summary>Titel unabhängig vom Feldnamen.</summary>
    public string? EffectiveTitle => Title ?? Name;
}

/// <summary>Optionsobjekt einer Berechtigungsanfrage.</summary>
internal sealed record AcpPermissionOptionDto(string? OptionId, string? Id, string? Name, string? Label, string? Kind)
{
    /// <summary>Options-ID unabhängig vom Feldnamen.</summary>
    public string? EffectiveId => OptionId ?? Id;

    /// <summary>Anzeigetext unabhängig vom Feldnamen.</summary>
    public string? EffectiveName => Name ?? Label;
}

/// <summary>session/request_permission-Requestparameter.</summary>
internal sealed record AcpRequestPermissionRequest(AcpPermissionToolCallDto? ToolCall, AcpPermissionOptionDto[] Options);

/// <summary>Inneres Outcome-Objekt einer Berechtigungsantwort.</summary>
internal sealed record AcpPermissionOutcome(string Outcome, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OptionId = null);

/// <summary>Result einer session/request_permission-Beantwortung.</summary>
internal sealed record AcpRequestPermissionResult(AcpPermissionOutcome Outcome);
