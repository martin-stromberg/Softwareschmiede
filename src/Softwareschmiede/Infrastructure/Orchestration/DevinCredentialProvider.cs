namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Nur lesender Zugriff auf das reale Devin-Credential des angemeldeten Benutzers.
/// Das Secret wird ausschließlich im Speicher des Hostprozesses an den authenticate-RPC übergeben;
/// es wird niemals in Dateien, Argumenten, Logs oder der isolierten Prozessumgebung abgelegt.</summary>
internal sealed class DevinCredentialProvider
{
    private readonly Func<string, string?> _environment;

    internal DevinCredentialProvider(Func<string, string?>? environment = null)
    {
        _environment = environment ?? Environment.GetEnvironmentVariable;
    }

    internal string CredentialPath
    {
        get
        {
            var appData = _environment("APPDATA");
            if (string.IsNullOrWhiteSpace(appData))
                throw new InvalidOperationException("APPDATA ist nicht verfügbar; die reale Devin-Credential-Datei kann nicht lokalisiert werden.");
            return Path.Combine(appData, "devin", "credentials.toml");
        }
    }

    internal string ReadApiKey()
    {
        var path = CredentialPath;
        if (!File.Exists(path))
            throw new InvalidOperationException("Die reale Devin-Credential-Datei '" + path + "' existiert nicht.");

        var matches = new List<string>();
        foreach (var line in File.ReadLines(path))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("windsurf_api_key", StringComparison.Ordinal))
                continue;
            var parts = trimmed.Split('=', 2);
            if (parts.Length == 2)
                matches.Add(parts[1].Trim().Trim('"', '\''));
        }

        if (matches.Count != 1 || string.IsNullOrWhiteSpace(matches[0]))
            throw new InvalidOperationException("Die reale Devin-Credential-Datei enthält keinen eindeutigen nicht-leeren windsurf_api_key.");
        return matches[0];
    }
}
