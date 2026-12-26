using Softwareschmiede.Domain.Interfaces;

namespace Softwareschmiede.Infrastructure.Orchestration;

internal sealed record DevinNativeExecutableResolution(string NativePath, string Source, IReadOnlyList<string> RejectedCandidates)
{
    /// <summary>Session-interne native Kandidaten, die bei der automatischen PATH-Suche gefunden,
    /// aber als flüchtige Isolationskopien verworfen wurden (Issue #604). Sie sind keine legitimen
    /// host-seitigen Installationskandidaten und erzeugen niemals eine Mehrdeutigkeit.</summary>
    internal IReadOnlyList<string> SessionInternalCandidates { get; init; } = Array.Empty<string>();
}

/// <summary>Öffentliche, stabile Einstellungsschlüssel der Devin-Orchestrierung. Der Schlüssel der
/// konfigurierten Executable wird von Persistenz, Fachdienst und Einstellungsdialog gemeinsam
/// referenziert — eine Umbenennung darf niemals nur eine der Stellen treffen, weil sonst die
/// Änderungserkennung der reinen Pfadänderung still entwertet würde.</summary>
public static class DevinOrchestrationSettingKeys
{
    /// <summary>Stabler Einstellungsschlüssel des Devin-Plugins für eine explizit konfigurierte native Executable.</summary>
    public const string ConfiguredExecutablePathSettingKey = "Softwareschmiede.Devin.ExecutablePath";
}

/// <summary>Auflösung der nativen devin.exe. npm-/cmd-/PowerShell-Shims werden fail-closed abgelehnt.</summary>
internal sealed class DevinNativeExecutableResolver
{
    internal const string ExplicitPathEnvironmentVariable = "SOFTWARESCHMIEDE_DEVIN_EXE";

    /// <summary>Stabler Einstellungsschlüssel des Devin-Plugins für eine explizit konfigurierte native Executable.</summary>
    internal const string ConfiguredExecutablePathSettingKey = DevinOrchestrationSettingKeys.ConfiguredExecutablePathSettingKey;

    /// <summary>Erstellt den produktiven Resolver genau so, wie ihn auch das Laufzeit-Backend verwendet:
    /// persistierte Plugin-Einstellung aus dem CredentialStore, danach Prozessumgebung und PATH.</summary>
    internal static DevinNativeExecutableResolver CreateProduction(ICredentialStore? credentialStore)
    {
        if (credentialStore is null)
        {
            throw new InvalidOperationException(
                "Die Devin-Executable-Auflösung benötigt den CredentialStore für die persistierte Plugin-Einstellung; ohne ihn ist nicht nachweisbar, ob eine verbindliche Konfiguration existiert. Die Orchestrierung bleibt fail-closed gesperrt.");
        }
        // Lesefehler des Stores werden bewusst nicht als „keine Konfiguration" interpretiert:
        // Sie laufen als Ausnahme aus der Auflösung und sperren fail-closed, statt still auf
        // Umgebung/PATH zurückzufallen und möglicherweise die falsche Executable zu verwenden.
        return new DevinNativeExecutableResolver(configuredPathProvider: () => credentialStore.GetCredential(ConfiguredExecutablePathSettingKey));
    }

    private readonly Func<string, string?> _environment;
    private readonly Func<string?>? _configuredPathProvider;

    internal DevinNativeExecutableResolver(Func<string, string?>? environment = null, Func<string?>? configuredPathProvider = null)
    {
        _environment = environment ?? Environment.GetEnvironmentVariable;
        _configuredPathProvider = configuredPathProvider;
    }

    internal DevinNativeExecutableResolution Resolve(string? explicitPath = null)
    {
        var rejected = new List<string>();
        var sessionInternal = new List<string>();
        var natives = new List<(string Path, string Source)>();
        foreach (var candidate in EnumerateCandidates(explicitPath))
        {
            if (string.IsNullOrWhiteSpace(candidate.Path) || !File.Exists(candidate.Path))
                continue;
            if (IsNativeDevin(candidate.Path))
            {
                // Issue #604: Flüchtige Kopien innerhalb der wegwerfbaren Session-Isolation sind
                // keine legitimen host-seitigen Installationskandidaten. Der Devin-Updater kann
                // ihren bin-Pfad in den persistenten Benutzer-PATH geschrieben haben; ohne diese
                // Filterung sperrte genau das jede Auflösung fail-closed in einer Endlosschleife.
                // Die Filterung gilt ausschließlich für die automatische PATH-Suche — ein explizit
                // konfigurierter Pfad (Parameter, Plugin-Einstellung, Umgebungsvariable) bleibt
                // strikt und wird niemals still verworfen.
                if (candidate.IsAutomaticPathCandidate && OrchestrationUserEnvironmentInspector.IsSessionInternalPath(candidate.Path))
                {
                    sessionInternal.Add(Path.GetFullPath(candidate.Path));
                    continue;
                }
                natives.Add((Path.GetFullPath(candidate.Path), candidate.Source));
                continue;
            }
            rejected.Add(candidate.Path);
        }

        var distinctNatives = natives
            .GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .ToArray();
        if (distinctNatives.Length == 1)
            return new DevinNativeExecutableResolution(distinctNatives[0].Path, distinctNatives[0].Source, rejected)
            {
                SessionInternalCandidates = sessionInternal,
            };
        if (distinctNatives.Length > 1)
        {
            throw new InvalidOperationException(
                "Es wurden mehrere unterschiedliche native devin.exe-Dateien gefunden; die Orchestrierung ist ohne eindeutige konfigurierte Executable fail-closed gesperrt. Kandidaten: "
                + string.Join(", ", distinctNatives.Select(x => x.Path))
                + ". Abhilfe: Die reale native devin.exe in den Devin-Einstellungen explizit konfigurieren (Einstellungsschlüssel "
                + ConfiguredExecutablePathSettingKey + ", z. B. %LOCALAPPDATA%\\devin\\cli\\bin\\devin.exe); die explizite Konfiguration löst die Mehrdeutigkeit verbindlich auf.");
        }

        var suffix = rejected.Count == 0 ? string.Empty : " Shim-/unbrauchbare Kandidaten: " + string.Join(", ", rejected) + ".";
        // Issue #604: Wurden ausschließlich session-interne Kopien gefunden und verworfen, ist die
        // PATH-Verschmutzung des Isolationsbruchs die mit Abstand wahrscheinlichste Ursache — der
        // Hinweis benennt sie mit der Abhilfe, statt den Befund als schlichtes „nicht gefunden"
        // unverständlich zu lassen.
        var sessionInternalSuffix = sessionInternal.Count == 0
            ? string.Empty
            : " Verworfene session-interne Kopien (flüchtige Isolationsverzeichnisse, keine legitimen Installationskandidaten): "
                + string.Join(", ", sessionInternal)
                + ". Abhilfe: Die reale native devin.exe in den Devin-Einstellungen explizit konfigurieren (Einstellungsschlüssel "
                + ConfiguredExecutablePathSettingKey + ", z. B. %LOCALAPPDATA%\\devin\\cli\\bin\\devin.exe) und die Einträge, die in ein orchestration-sessions-Verzeichnis zeigen, aus dem persistenten Benutzer-PATH (HKCU\\Environment\\Path) entfernen.";
        throw new InvalidOperationException("Es wurde keine eindeutige native devin.exe gefunden. Shims sind für die Orchestrierung nicht zulässig." + suffix + sessionInternalSuffix);
    }

    internal static bool IsNativeDevin(string path)
    {
        if (!string.Equals(Path.GetFileName(path), "devin.exe", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            using var stream = File.OpenRead(path);
            return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private IEnumerable<(string Path, string Source, bool IsAutomaticPathCandidate)> EnumerateCandidates(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            yield return (Environment.ExpandEnvironmentVariables(explicitPath), "expliziter Parameter", false);
            yield break;
        }

        var configuredSetting = _configuredPathProvider?.Invoke();
        if (!string.IsNullOrWhiteSpace(configuredSetting))
        {
            var expandedConfigured = Environment.ExpandEnvironmentVariables(configuredSetting);
            // Blanker Kommandoname (kein Verzeichnisanteil, nicht rooted — z. B. "devin" oder
            // "devin.exe"): Für das klassische Plugin ein funktionsfähiger Wert, weil Process.Start
            // ihn über den PATH auflöst. Er wird daher nicht als Dateipfad geprüft, sondern als
            // PATH-Suchbegriff behandelt; Native-Prüfung, Shim-Ablehnung und Eindeutigkeits-fail-closed
            // bleiben unverändert. Die Kandidatenkette endet anschließend wie bei jedem konfigurierten
            // Wert — kein Fallback auf Umgebungsvariable oder allgemeine PATH-Suche.
            if (IsBareCommandName(expandedConfigured))
            {
                foreach (var candidate in EnumeratePathSearchCandidates(expandedConfigured))
                    yield return (candidate, ConfiguredExecutablePathSettingKey + " (PATH-Suche)", true);
                yield break;
            }
            yield return (expandedConfigured, ConfiguredExecutablePathSettingKey, false);
            yield break;
        }

        var configured = _environment(ExplicitPathEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            yield return (Environment.ExpandEnvironmentVariables(configured), ExplicitPathEnvironmentVariable, false);
            yield break;
        }

        foreach (var candidate in EnumeratePathSearchCandidates("devin.exe"))
            yield return (candidate, "PATH", true);
    }

    /// <summary><see langword="true"/>, wenn der Wert ein blanker Kommandoname ohne jeden
    /// Verzeichnisanteil ist (kein Verzeichnistrenner, nicht rooted) — also genau die Form, die
    /// eine PATH-Auflösung erfordert statt einer direkten Dateipfadprüfung.</summary>
    private static bool IsBareCommandName(string value)
        => !Path.IsPathRooted(value)
            && !value.Contains(Path.DirectorySeparatorChar)
            && !value.Contains(Path.AltDirectorySeparatorChar);

    /// <summary>Enumerate die PATH-Kandidaten für einen Suchbegriff: Bei fehlender Erweiterung wird
    /// <c>.exe</c> ergänzt; ungültige Verzeichniseinträge werden best-effort übersprungen.</summary>
    private IEnumerable<string> EnumeratePathSearchCandidates(string searchName)
    {
        var pathValue = _environment("PATH");
        if (string.IsNullOrWhiteSpace(pathValue))
            yield break;
        var fileName = string.IsNullOrWhiteSpace(Path.GetExtension(searchName))
            ? searchName + ".exe"
            : searchName;
        foreach (var directory in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string candidate;
            try
            {
                candidate = Path.Combine(directory, fileName);
            }
            catch (ArgumentException)
            {
                continue;
            }
            yield return candidate;
        }
    }
}
