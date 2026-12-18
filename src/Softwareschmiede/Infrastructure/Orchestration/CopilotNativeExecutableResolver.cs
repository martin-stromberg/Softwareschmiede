namespace Softwareschmiede.Infrastructure.Orchestration;

internal sealed record CopilotNativeExecutableResolution(string NativePath, string Source, IReadOnlyList<string> RejectedCandidates);

internal sealed class CopilotNativeExecutableResolver
{
    internal const string ExplicitPathEnvironmentVariable = "SOFTWARESCHMIEDE_COPILOT_EXE";
    private readonly Func<string, string?> _environment;

    internal CopilotNativeExecutableResolver(Func<string, string?>? environment = null)
    {
        _environment = environment ?? Environment.GetEnvironmentVariable;
    }

    internal CopilotNativeExecutableResolution Resolve(string? explicitPath = null)
    {
        var rejected = new List<string>();
        foreach (var candidate in EnumerateCandidates(explicitPath))
        {
            if (string.IsNullOrWhiteSpace(candidate.Path) || !File.Exists(candidate.Path))
                continue;
            if (IsNativeCopilot(candidate.Path))
                return new CopilotNativeExecutableResolution(Path.GetFullPath(candidate.Path), candidate.Source, rejected);
            rejected.Add(candidate.Path);
        }

        var suffix = rejected.Count == 0 ? string.Empty : $" Shim-/unbrauchbare Kandidaten: {string.Join(", ", rejected)}.";
        throw new InvalidOperationException(
            "Es wurde keine native copilot.exe gefunden. npm-/cmd-Shims sind für die Orchestrierung nicht zulässig." + suffix);
    }

    internal static bool IsNativeCopilot(string path)
    {
        if (!OperatingSystem.IsWindows())
            return Path.GetFileName(path).Equals("copilot", StringComparison.Ordinal) && !path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        if (!string.Equals(Path.GetFileName(path), "copilot.exe", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            using var stream = File.OpenRead(path);
            return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private IEnumerable<(string Path, string Source)> EnumerateCandidates(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            yield return (explicitPath, "expliziter Parameter");
            yield break;
        }

        var configured = _environment(ExplicitPathEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            yield return (configured, ExplicitPathEnvironmentVariable);
            yield break;
        }

        var appData = _environment("APPDATA");
        if (!string.IsNullOrWhiteSpace(appData))
        {
            yield return (Path.Combine(appData, "npm", "node_modules", "@github", "copilot", "node_modules", "@github", "copilot-win32-x64", "copilot.exe"), "npm-Paket");
        }

        var localAppData = _environment("LOCALAPPDATA");
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            yield return (Path.Combine(localAppData, "Programs", "Microsoft VS Code", "bin", "copilot-shim", "copilot.exe"), "VS-Code-native-Shim");
        }

        var pathValue = _environment("PATH");
        if (string.IsNullOrWhiteSpace(pathValue))
            yield break;
        foreach (var directory in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string[] candidates;
            try
            {
                candidates =
                [
                    Path.Combine(directory, OperatingSystem.IsWindows() ? "copilot.exe" : "copilot"),
                    Path.Combine(directory, "copilot-shim", "copilot.exe"),
                    Path.Combine(directory, "node_modules", "@github", "copilot", "node_modules", "@github", "copilot-win32-x64", "copilot.exe"),
                ];
            }
            catch (ArgumentException)
            {
                // Ungültige PATH-Einträge werden ignoriert; fail-closed erfolgt erst, wenn kein anderer Kandidat existiert.
                continue;
            }

            yield return (candidates[0], "PATH");
            yield return (candidates[1], "PATH/copilot-shim");
            yield return (candidates[2], "PATH-npm-Paket");
        }
    }
}
