using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Interfaces;

namespace Softwareschmiede.Application.Services;

/// <summary>Ermittelt den kanonischen Eindeutigkeitsschlüssel einer Repository-Adresse
/// (<c>{pluginFamilie}|{kanonischer-alias}</c>, kleingeschrieben). Nutzt bevorzugt den
/// Kanonisierungsbaustein des jeweiligen SCM-Plugins (<see cref="IScmRepositoryAliasNormalizer"/>);
/// Plugins ohne Normalisierer fallen auf eine generische URL-/Pfad-Normalisierung zurück.
/// Der Schlüssel ist die Grundlage der datenbankseitigen Repository-Eindeutigkeit und der
/// Konflikterkennung in Altbeständen.</summary>
public sealed class RepositoryCanonicalizer(IPluginManager? pluginManager, ILogger<RepositoryCanonicalizer>? logger = null)
{
    private const string LegacyGitHubPluginType = "GitHub";
    private const string GitHubPluginPrefix = "Softwareschmiede.GitHub";

    /// <summary>Ermittelt den kanonischen Eindeutigkeitsschlüssel einer Repository-Adresse.</summary>
    /// <param name="pluginType">Der persistierte Plugin-Typ des Repositories.</param>
    /// <param name="repositoryUrl">Die Repository-Adresse (URL, SSH-Alias, <c>owner/name</c> oder lokaler Pfad).</param>
    /// <returns>Den kanonischen Schlüssel in Kleinschreibung.</returns>
    public string Canonicalize(string pluginType, string repositoryUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginType);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryUrl);

        // Die Plugin-Kanonisierung wird abschließend durch dieselbe generische Endform gebracht
        // wie der Fallback: So ist der Schlüssel unabhängig davon stabil, ob der Normalisierer
        // griff oder die Fallback-Form greifen musste (z. B. Parse-Fehler im Altbestand).
        var pluginCanonical = NormalizeWithPlugin(pluginType, repositoryUrl.Trim());
        var alias = NormalizeGeneric(pluginCanonical ?? repositoryUrl.Trim());
        var family = NormalizePluginFamily(pluginType);
        if (string.Equals(family, "github", StringComparison.Ordinal))
        {
            alias = EnsureDefaultHost(alias, "github.com");
        }

        return family + "|" + alias.ToLowerInvariant();
    }

    /// <summary>Normalisiert den Plugin-Typ auf eine stabile Familie, damit der Legacy-Typ
    /// <c>GitHub</c> und der Prefix <c>Softwareschmiede.GitHub</c> denselben Schlüsselraum teilen.</summary>
    internal static string NormalizePluginFamily(string pluginType)
    {
        if (string.Equals(pluginType, LegacyGitHubPluginType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(pluginType, GitHubPluginPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return "github";
        }

        const string prefix = "softwareschmiede.";
        var family = pluginType.Trim();
        if (family.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            family = family[prefix.Length..];
        }

        return family.ToLowerInvariant();
    }

    private string? NormalizeWithPlugin(string pluginType, string repositoryUrl)
    {
        if (pluginManager is null)
        {
            return null;
        }

        var plugin = pluginManager.GetSourceCodeManagementPlugins()
            .FirstOrDefault(x => string.Equals(x.PluginPrefix, pluginType, StringComparison.OrdinalIgnoreCase)
                                 || (string.Equals(pluginType, LegacyGitHubPluginType, StringComparison.OrdinalIgnoreCase)
                                     && string.Equals(x.PluginPrefix, GitHubPluginPrefix, StringComparison.OrdinalIgnoreCase)));
        if (plugin is not IScmRepositoryAliasNormalizer normalizer)
        {
            return null;
        }

        try
        {
            var canonical = normalizer.NormalizeRepositoryAlias(repositoryUrl);
            return string.IsNullOrWhiteSpace(canonical) ? null : canonical;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Ein nicht parsebarer Alias darf die Eindeutigkeit nicht aushebeln:
            // die generische Normalisierung übernimmt als definierte Fallback-Form.
            logger?.LogDebug(ex, "Plugin-Kanonisierung für eine Repository-Adresse fehlgeschlagen; generische Fallback-Normalisierung wird verwendet.");
            return null;
        }
    }

    /// <summary>Generische Fallback-Normalisierung für Plugins ohne eigenen Normalisierer:
    /// URLs werden auf <c>{schema}://{host}{pfad}</c> ohne <c>.git</c>-Suffix und ohne trailing
    /// Slash gebracht; SCP-artige SSH-Aliase (<c>git@host:owner/name.git</c>) werden in dieselbe
    /// Form überführt; lokale Pfade werden vereinheitlicht (Separatoren, ohne trailing Separator).</summary>
    internal static string NormalizeGeneric(string value)
    {
        // Die Transportform (HTTPS, SSH-URL, SCP-Alias) ist nicht Teil der Repository-Identität:
        // Dasselbe Remote ist über mehrere Zugriffswege erreichbar, daher kanonisiert die
        // Fallback-Form auf {host}[:port]/{pfad} ohne Schema. Das entspricht der Wirkung des
        // GitHub-Plugin-Normalisierers, der alle Formen auf dieselbe Host-/Pfad-Identität bringt.
        var scpMatch = System.Text.RegularExpressions.Regex.Match(
            value, @"\A(?<user>[A-Za-z0-9_.-]+)@(?<host>[A-Za-z0-9_.-]+):(?<path>.+)\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (scpMatch.Success)
        {
            var scpPath = TrimGitSuffix(scpMatch.Groups["path"].Value.Trim().Trim('/'));
            return $"{scpMatch.Groups["host"].Value}/{scpPath}";
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
        {
            var path = TrimGitSuffix(uri.AbsolutePath.Trim('/'));
            var port = uri.IsDefaultPort ? string.Empty : ":" + uri.Port;
            return $"{uri.Host}{port}/{path}";
        }

        // Lokaler Pfad oder owner/name-Alias.
        var trimmed = TrimGitSuffix(value.Trim().Replace('\\', '/').TrimEnd('/'));
        return trimmed;
    }

    /// <summary>Ergänzt den Standardhost bei Kurzaliasen der Form <c>owner/repo</c> (genau zwei
    /// Pfadsegmente ohne Hostangabe), damit die Fallback-Endform identisch zur Plugin-Kanonisierung
    /// ist — unabhängig davon, ob der Plugin-Normalisierer zur Laufzeit verfügbar war (z. B. im
    /// Start-Backfill ohne geladene Plugins oder nach einem Parse-Fehler). Bereits hostförmige
    /// Adressen (drei oder mehr Segmente bzw. Port-/Laufwerksangabe im ersten Segment) bleiben
    /// unverändert.</summary>
    internal static string EnsureDefaultHost(string alias, string defaultHost)
    {
        var segments = alias.Split('/');
        if (segments.Length != 2)
        {
            return alias;
        }

        var first = segments[0];
        if (first.Contains('.') || first.Contains(':'))
        {
            return alias;
        }

        return $"{defaultHost}/{alias}";
    }

    private static string TrimGitSuffix(string path)
        => path.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
}
