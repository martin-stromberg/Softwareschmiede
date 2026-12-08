namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Zentrale Normalisierung des optionalen GitHub-Tokens für Discovery-Moduswahl,
/// Validierung und Authorization-Header.</summary>
internal static class GitHubTokenNormalizer
{
    /// <summary>Entfernt führende/folgende Leerzeichen und behandelt whitespace-only
    /// einheitlich als nicht konfiguriertes Token.</summary>
    public static string? Normalize(string? token)
        => string.IsNullOrWhiteSpace(token) ? null : token.Trim();
}
