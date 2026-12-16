namespace Softwareschmiede.Infrastructure.Orchestration;

internal sealed record DevinNativeExecutableResolution(string NativePath, string Source, IReadOnlyList<string> RejectedCandidates);

/// <summary>Auflösung der nativen devin.exe. npm-/cmd-/PowerShell-Shims werden fail-closed abgelehnt.</summary>
internal sealed class DevinNativeExecutableResolver
{
    internal const string ExplicitPathEnvironmentVariable = "SOFTWARESCHMIEDE_DEVIN_EXE";
    private readonly Func<string, string?> _environment;

    internal DevinNativeExecutableResolver(Func<string, string?>? environment = null)
    {
        _environment = environment ?? Environment.GetEnvironmentVariable;
    }

    internal DevinNativeExecutableResolution Resolve(string? explicitPath = null)
    {
        var rejected = new List<string>();
        foreach (var candidate in EnumerateCandidates(explicitPath))
        {
            if (string.IsNullOrWhiteSpace(candidate.Path) || !File.Exists(candidate.Path))
                continue;
            if (IsNativeDevin(candidate.Path))
                return new DevinNativeExecutableResolution(Path.GetFullPath(candidate.Path), candidate.Source, rejected);
            rejected.Add(candidate.Path);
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
