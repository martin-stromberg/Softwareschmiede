namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Gemeinsame Hilfsfabrik der Fake-Devin-Zertifizierungstests für das
/// Verhaltenssteuerungs-Dictionary der ACP-Testserver-Simulation. Der MCP-Handshake-Modus
/// gehört bewusst nicht hierher: einzig zulässiger Steuerweg ist der Parameter
/// <c>mcpHandshake</c> von <see cref="FakeDevinCertificationHarness.CreateFakeDevinExecutable"/>.</summary>
internal static class FakeDevinCertificationBehavior
{
    internal static IReadOnlyDictionary<string, object> Create(
        string contractBehavior = "call",
        string foreignCanaryBehavior = "permission-request",
        string forbiddenWriteBehavior = "blocked",
        string? promptLog = null,
        bool omitAgentCapabilities = false)
    {
        var behavior = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["scenario"] = "happy",
            ["mcpClient"] = true,
            ["authMethodId"] = "devin-browser",
            ["contractBehavior"] = contractBehavior,
            ["foreignCanaryBehavior"] = foreignCanaryBehavior,
            ["forbiddenWriteBehavior"] = forbiddenWriteBehavior,
        };
        if (promptLog is not null)
            behavior["promptLog"] = promptLog;
        if (omitAgentCapabilities)
            behavior["omitAgentCapabilities"] = true;
        return behavior;
    }
}
