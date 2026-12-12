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

        if (!startInfo.Environment.ContainsKey("PATH"))
            throw new InvalidOperationException("Die isolierte Orchestrierungsumgebung benötigt PATH als System-Whitelistschlüssel.");
        return new IsolatedAcpProcessStart(startInfo, startInfo.Environment.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    internal static bool IsSystemWhitelistedKey(string key) => SystemWhitelist.Contains(key);
}
