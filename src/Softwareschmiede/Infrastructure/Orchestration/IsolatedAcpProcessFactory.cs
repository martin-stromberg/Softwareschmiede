using System.Collections;
using System.Diagnostics;
using System.Text;

namespace Softwareschmiede.Infrastructure.Orchestration;

internal sealed record IsolatedAcpProcessStart(ProcessStartInfo StartInfo, IReadOnlyList<string> EffectiveEnvironmentKeys);

internal static class IsolatedAcpProcessFactory
{
    private static readonly IReadOnlySet<string> SystemWhitelist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "PATH",
        "SYSTEMROOT",
        "WINDIR",
        "SYSTEMDRIVE",
        "COMSPEC",
        "PATHEXT",
        "TEMP",
        "TMP",
        "USERPROFILE",
        "APPDATA",
        "LOCALAPPDATA",
        "HOMEDRIVE",
        "HOMEPATH",
        "HTTP_PROXY",
        "HTTPS_PROXY",
        "NO_PROXY",
        "http_proxy",
        "https_proxy",
        "no_proxy",
        "LANG",
        "LC_ALL",
        "LC_CTYPE",
        "TZ",
    };

    internal static IsolatedAcpProcessStart Create(OrchestrationLaunchSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var startInfo = new ProcessStartInfo
        {
            FileName = spec.FileName,
            WorkingDirectory = spec.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        foreach (var argument in spec.Arguments)
            startInfo.ArgumentList.Add(argument);

        // ProcessStartInfo.Environment ist unter .NET bereits mit einer Kopie der Elternumgebung
        // vorbelegt. Für die Orchestrierung ist genau diese Vorbelegung ein Vertraulichkeitsrisiko:
        // Sie wird vollständig entfernt und anschließend ausschließlich aus den benannten
        // System-/Proxy-/Locale-Grundlagen plus Plugin-deklarierten Schlüsseln neu aufgebaut.
        startInfo.Environment.Clear();
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && SystemWhitelist.Contains(key) && entry.Value is string value)
                startInfo.Environment[key] = value;
        }
        foreach (var pair in spec.EnvironmentVariables)
        {
            if (SystemWhitelist.Contains(pair.Key))
                throw new InvalidOperationException($"Der deklarierte Orchestrierungsschlüssel '{pair.Key}' darf keinen System-Whitelistschlüssel überschreiben.");
            startInfo.Environment[pair.Key] = pair.Value;
        }

        if (spec.ControlledSystemEnvironmentOverrides is not null)
        {
            ValidateControlledSystemEnvironmentOverrides(spec);
            foreach (var pair in spec.ControlledSystemEnvironmentOverrides.Overrides)
                startInfo.Environment[pair.Key] = pair.Value;
        }

        if (!startInfo.Environment.ContainsKey("PATH"))
            throw new InvalidOperationException("Die isolierte Orchestrierungsumgebung benötigt PATH als System-Whitelistschlüssel.");
        return new IsolatedAcpProcessStart(startInfo, startInfo.Environment.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    internal static bool IsSystemWhitelistedKey(string key) => SystemWhitelist.Contains(key);

    private static readonly IReadOnlySet<string> OverridableHomeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "HOME",
        "USERPROFILE",
        "APPDATA",
        "LOCALAPPDATA",
        "XDG_CONFIG_HOME",
        "XDG_DATA_HOME",
        "XDG_CACHE_HOME",
        "XDG_STATE_HOME",
        "TEMP",
        "TMP",
    };

    private static void ValidateControlledSystemEnvironmentOverrides(OrchestrationLaunchSpec spec)
    {
        var isolation = spec.ControlledSystemEnvironmentOverrides!;
        if (isolation.Overrides.Count == 0)
            throw new InvalidOperationException("Die kontrollierte Home-Isolation enthält keine Overrides.");
        var root = Path.GetFullPath(isolation.SessionRoot);
        if (root.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidOperationException("Das Sessionroot der Home-Isolation darf kein UNC-Pfad sein.");
        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var pair in isolation.Overrides)
        {
            if (!OverridableHomeKeys.Contains(pair.Key))
                throw new InvalidOperationException($"Der Systemschlüssel '{pair.Key}' ist für die kontrollierte Home-Isolation nicht freigegeben.");
            if (spec.EnvironmentVariables.ContainsKey(pair.Key))
                throw new InvalidOperationException($"Der Systemschlüssel '{pair.Key}' kollidiert mit einer pluginseitigen Umgebungsvariable.");
            if (string.IsNullOrWhiteSpace(pair.Value) || !Path.IsPathFullyQualified(pair.Value) || pair.Value.StartsWith(@"\\", StringComparison.Ordinal))
                throw new InvalidOperationException($"Der kontrollierte Zielpfad für '{pair.Key}' ist kein lokaler vollqualifizierter Pfad.");
            var target = Path.GetFullPath(pair.Value);
            if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Der kontrollierte Zielpfad für '{pair.Key}' liegt außerhalb des Sessionroots.");
            if (ContainsReparsePoint(root) || ContainsReparsePoint(target))
                throw new InvalidOperationException($"Der kontrollierte Zielpfad für '{pair.Key}' enthält einen Symlink/Junction-Bestandteil.");
        }
    }

    private static bool ContainsReparsePoint(string path)
    {
        try
        {
            var current = new DirectoryInfo(Path.GetFullPath(path));
            while (current is not null)
            {
                if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    return true;
                current = current.Parent;
            }
        }
        catch (Exception)
        {
            // Pfadprüfung ist fail-closed: Nicht auswertbare Pfadbestandteile gelten als unsicher.
            return true;
        }
        return false;
    }
}
