using Softwareschmiede.Domain.Interfaces;

namespace Softwareschmiede.Infrastructure.Orchestration;

internal sealed record DevinNativeExecutableResolution(string NativePath, string Source, IReadOnlyList<string> RejectedCandidates);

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
        var natives = new List<(string Path, string Source)>();
        foreach (var candidate in EnumerateCandidates(explicitPath))
        {
            if (string.IsNullOrWhiteSpace(candidate.Path) || !File.Exists(candidate.Path))
                continue;
            if (IsNativeDevin(candidate.Path))
            {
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
            return new DevinNativeExecutableResolution(distinctNatives[0].Path, distinctNatives[0].Source, rejected);
        if (distinctNatives.Length > 1)
        {
            throw new InvalidOperationException(
                "Es wurden mehrere unterschiedliche native devin.exe-Dateien gefunden; die Orchestrierung ist ohne eindeutige konfigurierte Executable fail-closed gesperrt. Kandidaten: "
                + string.Join(", ", distinctNatives.Select(x => x.Path))
                + ".");
        }

        var suffix = rejected.Count == 0 ? string.Empty : " Shim-/unbrauchbare Kandidaten: " + string.Join(", ", rejected) + ".";
        throw new InvalidOperationException("Es wurde keine eindeutige native devin.exe gefunden. Shims sind für die Orchestrierung nicht zulässig." + suffix);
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

    private IEnumerable<(string Path, string Source)> EnumerateCandidates(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            yield return (Environment.ExpandEnvironmentVariables(explicitPath), "expliziter Parameter");
            yield break;
        }

        var configuredSetting = _configuredPathProvider?.Invoke();
        if (!string.IsNullOrWhiteSpace(configuredSetting))
        {
            yield return (Environment.ExpandEnvironmentVariables(configuredSetting), ConfiguredExecutablePathSettingKey);
            yield break;
        }

        var configured = _environment(ExplicitPathEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            yield return (Environment.ExpandEnvironmentVariables(configured), ExplicitPathEnvironmentVariable);
            yield break;
        }

        var pathValue = _environment("PATH");
        if (string.IsNullOrWhiteSpace(pathValue))
            yield break;
        foreach (var directory in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string candidate;
            try
            {
                candidate = Path.Combine(directory, "devin.exe");
            }
            catch (ArgumentException)
            {
                continue;
            }
            yield return (candidate, "PATH");
        }
    }
}
