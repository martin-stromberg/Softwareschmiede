using FluentAssertions;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Architekturtests der SCM-neutralen zentralen Auftragsverwaltung.</summary>
public sealed class ScmWorkOrderArchitectureTests
{
    /// <summary>Der SCM-neutrale Namespace darf keine GitHub-spezifische Implementierung
    /// referenzieren; Providerwissen bleibt ausschließlich in der GitHub-Eingangs- und
    /// Transformationskomponente. Ein zweites SCM benötigt dadurch nur Empfang, Authentifizierung
    /// und Transformation in dasselbe generische Modell.</summary>
    [Fact]
    public void CentralScmWorkOrderManagementHasNoGitHubDependency()
    {
        var scmDirectory = LocateScmSourceDirectory();
        var sources = Directory.GetFiles(scmDirectory, "*.cs", SearchOption.TopDirectoryOnly)
            .Select(path => (Path: Path.GetFileName(path), Text: File.ReadAllText(path)))
            .ToList();
        sources.Should().NotBeEmpty();

        foreach (var source in sources)
        {
            source.Text.Should().NotContain(
                "Softwareschmiede.StatusServer.GitHub",
                because: $"{source.Path} gehört zur SCM-neutralen Auftragsverwaltung");
            source.Text.Should().NotContain(
                "GitHub",
                because: $"{source.Path} darf keine Provider-Typen oder Provider-Namen kennen");
        }
    }

    private static string LocateScmSourceDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "server", "Softwareschmiede.StatusServer", "Scm");
            if (Directory.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Das Quellverzeichnis server/Softwareschmiede.StatusServer/Scm wurde nicht gefunden.");
    }
}
