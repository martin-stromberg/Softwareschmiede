using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests für den ProjektService.</summary>
public sealed class ProjectServiceTests : IDisposable
{
    private readonly Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext _db;
    private readonly Mock<ILogger<ProjectService>> _loggerMock;
    private readonly Mock<IPluginManager> _pluginManagerMock;
    private readonly ProjectService _sut;

    /// <summary>ProjektServiceTests.</summary>
    public ProjectServiceTests()
    {
        _db = TestDbContextFactory.Create();
        _loggerMock = new Mock<ILogger<ProjectService>>();
        _pluginManagerMock = new Mock<IPluginManager>();
        _pluginManagerMock.Setup(p => p.GetSourceCodeManagementPlugins()).Returns([]);
        _sut = new ProjectService(_db, _loggerMock.Object, _pluginManagerMock.Object);
    }

    /// <summary>Dispose.</summary>
    public void Dispose() => _db.Dispose();

    private static Mock<IGitPlugin> CreatePluginMockWithRepositories(params AvailableRepository[] repositories)
    {
        // Der Mock steht stellvertretend für das GitHub-Plugin: Die Eindeutigkeits-/Zuordnungsvergleiche
        // kanonisieren pluginfamilienbasiert, sodass Listen-Plugin und zugeordnete Zeilen ("GitHub")
        // denselben Familien-Schlüsselraum teilen müssen.
        var mock = new Mock<IGitPlugin>();
        mock.Setup(p => p.PluginName).Returns("GitHub");
        mock.Setup(p => p.PluginPrefix).Returns("GitHub");
        mock.Setup(p => p.GetAvailableRepositoriesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(repositories);
        return mock;
    }

    /// <summary>GetUnassignedRepositoriesAsync gibt alle Repositories zurück, wenn keine zugeordnet sind.</summary>
    [Fact]
    public async Task GetUnassignedRepositoriesAsync_ShouldReturnAllRepositories_WhenAllUnassigned()
    {
        // Arrange
        var repo1 = new AvailableRepository("repo1", DateTime.UtcNow, "owner/repo1", "https://github.com/owner/repo1");
        var repo2 = new AvailableRepository("repo2", DateTime.UtcNow, "owner/repo2", "https://github.com/owner/repo2");
        var plugin = CreatePluginMockWithRepositories(repo1, repo2);
        _pluginManagerMock.Setup(p => p.GetSourceCodeManagementPlugins()).Returns([plugin.Object]);
        var sut = new ProjectService(_db, _loggerMock.Object, _pluginManagerMock.Object);

        // Act
        var result = (await sut.GetUnassignedRepositoriesAsync(TestContext.Current.CancellationToken)).ToList();

        // Assert
        result.Should().HaveCount(2);
        result.Should().Contain(r => r.Url == "https://github.com/owner/repo1");
        result.Should().Contain(r => r.Url == "https://github.com/owner/repo2");
    }

    /// <summary>GetUnassignedRepositoriesAsync filtert zugeordnete Repositories heraus.</summary>
    [Fact]
    public async Task GetUnassignedRepositoriesAsync_ShouldExcludeAssignedRepositories()
    {
        // Arrange
        var project = await _sut.CreateAsync("Test-Projekt", null, TestContext.Current.CancellationToken);
        await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/owner/repo1", "owner/repo1", ct: TestContext.Current.CancellationToken);

        var repoAssigned = new AvailableRepository("repo1", DateTime.UtcNow, "owner/repo1", "https://github.com/owner/repo1");
        var repoFree = new AvailableRepository("repo2", DateTime.UtcNow, "owner/repo2", "https://github.com/owner/repo2");
        var plugin = CreatePluginMockWithRepositories(repoAssigned, repoFree);
        _pluginManagerMock.Setup(p => p.GetSourceCodeManagementPlugins()).Returns([plugin.Object]);
        var sut = new ProjectService(_db, _loggerMock.Object, _pluginManagerMock.Object);

        // Act
        var result = (await sut.GetUnassignedRepositoriesAsync(TestContext.Current.CancellationToken)).ToList();

        // Assert
        result.Should().HaveCount(1);
        result.Single().Url.Should().Be("https://github.com/owner/repo2");
    }

    /// <summary>GetUnassignedRepositoriesAsync sortiert primär nach UpdatedAt absteigend, sekundär nach Name aufsteigend.</summary>
    [Fact]
    public async Task GetUnassignedRepositoriesAsync_ShouldSortByUpdatedAtDescendingThenByNameAscending()
    {
        // Arrange
        var older = DateTime.UtcNow.AddDays(-2);
        var newer = DateTime.UtcNow.AddDays(-1);
        var repos = new[]
        {
            new AvailableRepository("b-repo", older, "owner/b-repo", "https://github.com/owner/b-repo"),
            new AvailableRepository("a-repo", newer, "owner/a-repo", "https://github.com/owner/a-repo"),
            new AvailableRepository("c-repo", older, "owner/c-repo", "https://github.com/owner/c-repo"),
        };
        var plugin = CreatePluginMockWithRepositories(repos);
        _pluginManagerMock.Setup(p => p.GetSourceCodeManagementPlugins()).Returns([plugin.Object]);
        var sut = new ProjectService(_db, _loggerMock.Object, _pluginManagerMock.Object);

        // Act
        var result = (await sut.GetUnassignedRepositoriesAsync(TestContext.Current.CancellationToken)).ToList();

        // Assert
        result.Should().HaveCount(3);
        result[0].Name.Should().Be("a-repo");
        result[1].Name.Should().Be("b-repo");
        result[2].Name.Should().Be("c-repo");
    }

    /// <summary>GetUnassignedRepositoriesAsync ignoriert fehlerhafte Plugins und gibt Ergebnisse der anderen zurück.</summary>
    [Fact]
    public async Task GetUnassignedRepositoriesAsync_ShouldHandlePluginError_AndContinueWithOtherPlugins()
    {
        // Arrange
        var faultyPlugin = new Mock<IGitPlugin>();
        faultyPlugin.Setup(p => p.PluginName).Returns("FaultyPlugin");
        faultyPlugin.Setup(p => p.GetAvailableRepositoriesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Verbindungsfehler"));

        var workingRepo = new AvailableRepository("working-repo", DateTime.UtcNow, "owner/working", "https://github.com/owner/working");
        var workingPlugin = CreatePluginMockWithRepositories(workingRepo);

        _pluginManagerMock.Setup(p => p.GetSourceCodeManagementPlugins())
            .Returns([faultyPlugin.Object, workingPlugin.Object]);
        var sut = new ProjectService(_db, _loggerMock.Object, _pluginManagerMock.Object);

        // Act
        var result = (await sut.GetUnassignedRepositoriesAsync(TestContext.Current.CancellationToken)).ToList();

        // Assert
        result.Should().HaveCount(1);
        result.Single().Url.Should().Be("https://github.com/owner/working");
    }

    /// <summary>GetUnassignedRepositoriesAsync gibt eine leere Liste zurück, wenn alle Repositories zugeordnet sind.</summary>
    [Fact]
    public async Task GetUnassignedRepositoriesAsync_ShouldReturnEmptyList_WhenAllRepositoriesAssigned()
    {
        // Arrange
        var project = await _sut.CreateAsync("Test-Projekt", null, TestContext.Current.CancellationToken);
        await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/owner/repo1", "owner/repo1", ct: TestContext.Current.CancellationToken);

        var repo = new AvailableRepository("repo1", DateTime.UtcNow, "owner/repo1", "https://github.com/owner/repo1");
        var plugin = CreatePluginMockWithRepositories(repo);
        _pluginManagerMock.Setup(p => p.GetSourceCodeManagementPlugins()).Returns([plugin.Object]);
        var sut = new ProjectService(_db, _loggerMock.Object, _pluginManagerMock.Object);

        // Act
        var result = (await sut.GetUnassignedRepositoriesAsync(TestContext.Current.CancellationToken)).ToList();

        // Assert
        result.Should().BeEmpty();
    }

    /// <summary>CreateAsync erstellt ein neues Projekt mit Aktiv-Status und gibt es zurück.</summary>
    [Fact]
    public async Task CreateAsync_ShouldCreateProjectWithActiveStatus_WhenCalledWithValidName()
    {
        // Arrange
        const string name = "Testprojekt";
        const string description = "Eine Beschreibung";

        // Act
        var result = await _sut.CreateAsync(name, description, TestContext.Current.CancellationToken);

        // Assert
        result.Should().NotBeNull();
        result.Id.Should().NotBeEmpty();
        result.Name.Should().Be(name);
        result.Description.Should().Be(description);
        result.Status.Should().Be(ProjectStatus.Active);
        result.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
    }

    /// <summary>CreateAsync persistiert das Projekt in der Datenbank.</summary>
    [Fact]
    public async Task CreateAsync_ShouldPersistProject_WhenCalledWithValidName()
    {
        // Arrange & Act
        var result = await _sut.CreateAsync("Persistiertes Projekt", null, TestContext.Current.CancellationToken);

        // Assert
        var persisted = await _sut.GetByIdAsync(result.Id, TestContext.Current.CancellationToken);
        persisted.Should().NotBeNull();
        persisted!.Name.Should().Be("Persistiertes Projekt");
    }

    /// <summary>GetAllAsync gibt alle Projekte alphabetisch sortiert zurück.</summary>
    [Fact]
    public async Task GetAllAsync_ShouldReturnAllProjectsOrderedByName_WhenMultipleProjectsExist()
    {
        // Arrange
        await _sut.CreateAsync("Zebra Projekt", null, TestContext.Current.CancellationToken);
        await _sut.CreateAsync("Alpha Projekt", null, TestContext.Current.CancellationToken);
        await _sut.CreateAsync("Mitte Projekt", null, TestContext.Current.CancellationToken);

        // Act
        var result = await _sut.GetAllAsync(TestContext.Current.CancellationToken);

        // Assert
        result.Should().HaveCount(3);
        result[0].Name.Should().Be("Alpha Projekt");
        result[1].Name.Should().Be("Mitte Projekt");
        result[2].Name.Should().Be("Zebra Projekt");
    }

    /// <summary>GetByIdAsync gibt null zurück wenn kein Projekt mit der ID existiert.</summary>
    [Fact]
    public async Task GetByIdAsync_ShouldReturnNull_WhenProjectDoesNotExist()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();

        // Act
        var result = await _sut.GetByIdAsync(nonExistentId, TestContext.Current.CancellationToken);

        // Assert
        result.Should().BeNull();
    }

    /// <summary>UpdateAsync aktualisiert Name und Beschreibung des Projekts.</summary>
    [Fact]
    public async Task UpdateAsync_ShouldUpdateNameAndDescription_WhenProjectExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Alter Name", "Alte Beschreibung", TestContext.Current.CancellationToken);

        // Act
        var result = await _sut.UpdateAsync(project.Id, "Neuer Name", "Neue Beschreibung", TestContext.Current.CancellationToken);

        // Assert
        result.Name.Should().Be("Neuer Name");
        result.Description.Should().Be("Neue Beschreibung");
    }

    /// <summary>UpdateAsync wirft InvalidOperationException wenn Projekt nicht gefunden.</summary>
    [Fact]
    public async Task UpdateAsync_ShouldThrowInvalidOperationException_WhenProjectDoesNotExist()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();

        // Act
        var act = () => _sut.UpdateAsync(nonExistentId, "Name", null);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*{nonExistentId}*");
    }

    /// <summary>ArchivierenAsync setzt den Status auf Archiviert.</summary>
    [Fact]
    public async Task ArchiveAsync_ShouldSetStatusToArchived_WhenProjectExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Zu archivierendes Projekt", null, TestContext.Current.CancellationToken);

        // Act
        await _sut.ArchiveAsync(project.Id, TestContext.Current.CancellationToken);

        // Assert
        var result = await _sut.GetByIdAsync(project.Id, TestContext.Current.CancellationToken);
        result!.Status.Should().Be(ProjectStatus.Archived);
    }

    /// <summary>ArchivierenAsync wirft InvalidOperationException wenn Projekt nicht gefunden.</summary>
    [Fact]
    public async Task ArchiveAsync_ShouldThrowInvalidOperationException_WhenProjectDoesNotExist()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();

        // Act
        var act = () => _sut.ArchiveAsync(nonExistentId);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>DeleteAsync entfernt das Projekt aus der Datenbank.</summary>
    [Fact]
    public async Task DeleteAsync_ShouldRemoveProject_WhenProjectExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Zu löschendes Projekt", null, TestContext.Current.CancellationToken);

        // Act
        await _sut.DeleteAsync(project.Id, TestContext.Current.CancellationToken);

        // Assert
        var result = await _sut.GetByIdAsync(project.Id, TestContext.Current.CancellationToken);
        result.Should().BeNull();
    }

    /// <summary>DeleteAsync wirft InvalidOperationException wenn Projekt nicht gefunden.</summary>
    [Fact]
    public async Task DeleteAsync_ShouldThrowInvalidOperationException_WhenProjectDoesNotExist()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();

        // Act
        var act = () => _sut.DeleteAsync(nonExistentId);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>AddRepositoryAsync fügt ein Repository zum Projekt hinzu.</summary>
    [Fact]
    public async Task AddRepositoryAsync_ShouldAddRepository_WhenProjectExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit Repository", null, TestContext.Current.CancellationToken);

        // Act
        var repo = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/repo", "test/repo", ct: TestContext.Current.CancellationToken);

        // Assert
        repo.Should().NotBeNull();
        repo.ProjectId.Should().Be(project.Id);
        repo.RepositoryUrl.Should().Be("https://github.com/test/repo");
        repo.RepositoryName.Should().Be("test/repo");
        repo.Active.Should().BeTrue();
    }

    /// <summary>AddRepositoryAsync übernimmt SourceDirectory als RepositoryUrl für LocalDirectoryPlugin.</summary>
    [Fact]
    public async Task AddRepositoryAsync_ShouldUseSourceDirectoryForLocalDirectoryPlugin_WhenFieldValuesAreValid()
    {
        // Arrange
        var project = await _sut.CreateAsync("Lokales Projekt", null, TestContext.Current.CancellationToken);
        var sourceDirectory = @"C:\repos\local-source";

        // Act
        var repo = await _sut.AddRepositoryAsync(project.Id, "LocalDirectoryPlugin", new Dictionary<string, string>
        {
            ["SourceDirectory"] = sourceDirectory
        }, TestContext.Current.CancellationToken);

        // Assert
        repo.RepositoryUrl.Should().Be(sourceDirectory);
        repo.RepositoryName.Should().Be("local-source");
        repo.PluginType.Should().Be("LocalDirectoryPlugin");
    }

    /// <summary>AddRepositoryAsync validiert SourceDirectory für LocalDirectoryPlugin als Pflichtfeld.</summary>
    [Fact]
    public async Task AddRepositoryAsync_ShouldThrow_WhenSourceDirectoryIsMissingForLocalDirectoryPlugin()
    {
        // Arrange
        var project = await _sut.CreateAsync("Lokales Projekt ohne SourceDirectory", null, TestContext.Current.CancellationToken);

        // Act
        var act = () => _sut.AddRepositoryAsync(
            project.Id,
            "LocalDirectoryPlugin",
            new Dictionary<string, string>());

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*SourceDirectory*Pflichtfeld*");
    }

    /// <summary>AddRepositoryAsync mappt im String-Overload repositoryUrl auf SourceDirectory für LocalDirectoryPlugin.</summary>
    [Fact]
    public async Task AddRepositoryAsync_ShouldMapRepositoryUrlToSourceDirectory_WhenUsingStringOverloadForLocalDirectoryPlugin()
    {
        // Arrange
        var project = await _sut.CreateAsync("Lokales Projekt per String-Overload", null, TestContext.Current.CancellationToken);
        var sourceDirectory = @"C:\repos\local-source";

        // Act
        var repo = await _sut.AddRepositoryAsync(project.Id, "LocalDirectoryPlugin", sourceDirectory, string.Empty, ct: TestContext.Current.CancellationToken);

        // Assert
        repo.RepositoryUrl.Should().Be(sourceDirectory);
        repo.RepositoryName.Should().Be("local-source");
        repo.PluginType.Should().Be("LocalDirectoryPlugin");
    }

    /// <summary>AddRepositoryAsync trimmt SourceDirectory und leitet den Namen trotz Trailing-Separator korrekt ab.</summary>
    [Theory]
    [InlineData(@"  C:\repos\team-a  ", "team-a")]
    [InlineData(@"C:\repos\team-b\", "team-b")]
    public async Task AddRepositoryAsync_ShouldHandleTrimAndTrailingSeparator_ForLocalDirectorySourceDirectory(
        string sourceDirectoryInput,
        string expectedRepositoryName)
    {
        // Arrange
        var project = await _sut.CreateAsync("Lokales Projekt mit Randfällen", null, TestContext.Current.CancellationToken);

        // Act
        var repo = await _sut.AddRepositoryAsync(project.Id, "LocalDirectoryPlugin", new Dictionary<string, string>
        {
            ["SourceDirectory"] = sourceDirectoryInput
        }, TestContext.Current.CancellationToken);

        // Assert
        repo.RepositoryUrl.Should().Be(sourceDirectoryInput.Trim());
        repo.RepositoryName.Should().Be(expectedRepositoryName);
    }

    /// <summary>AddRepositoryAsync validiert RepositoryUrl für GitHub-Plugins als Pflichtfeld.</summary>
    [Theory]
    [InlineData("GitHub")]
    [InlineData("Softwareschmiede.GitHub")]
    public async Task AddRepositoryAsync_ShouldThrow_WhenRepositoryUrlIsMissingForGitHubPlugin(string pluginPrefix)
    {
        // Arrange
        var project = await _sut.CreateAsync("GitHub-Projekt ohne URL", null, TestContext.Current.CancellationToken);

        // Act
        var act = () => _sut.AddRepositoryAsync(
            project.Id,
            pluginPrefix,
            new Dictionary<string, string>
            {
                ["RepositoryName"] = "owner/repo"
            });

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*RepositoryUrl*Pflichtfeld*");
    }

    /// <summary>AddRepositoryAsync validiert RepositoryName für GitHub-Plugins als Pflichtfeld.</summary>
    [Theory]
    [InlineData("GitHub")]
    [InlineData("Softwareschmiede.GitHub")]
    public async Task AddRepositoryAsync_ShouldThrow_WhenRepositoryNameIsMissingForGitHubPlugin(string pluginPrefix)
    {
        // Arrange
        var project = await _sut.CreateAsync("GitHub-Projekt ohne Name", null, TestContext.Current.CancellationToken);

        // Act
        var act = () => _sut.AddRepositoryAsync(
            project.Id,
            pluginPrefix,
            new Dictionary<string, string>
            {
                ["RepositoryUrl"] = "https://github.com/owner/repo"
            });

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*RepositoryName*Pflichtfeld*");
    }

    /// <summary>AddRepositoryAsync leitet für Non-GitHub-Plugins den RepositoryName aus der URL ab, wenn kein Name gesetzt ist.</summary>
    [Fact]
    public async Task AddRepositoryAsync_ShouldDeriveRepositoryName_FromRepositoryUrl_WhenNameMissing_ForNonGitHubPlugin()
    {
        // Arrange
        var project = await _sut.CreateAsync("Custom-SCM ohne Namen", null, TestContext.Current.CancellationToken);

        // Act
        var repo = await _sut.AddRepositoryAsync(project.Id, "Softwareschmiede.CustomScm", new Dictionary<string, string>
        {
            ["RepositoryUrl"] = "https://github.com/owner/repo"
        }, TestContext.Current.CancellationToken);

        // Assert
        repo.RepositoryName.Should().Be("repo");
    }

    /// <summary>AddRepositoryAsync leitet für Non-GitHub-Plugins den RepositoryName aus einem lokalen Pfad ab.</summary>
    [Fact]
    public async Task AddRepositoryAsync_ShouldDeriveRepositoryName_FromLocalPath_WhenNameMissing_ForNonGitHubPlugin()
    {
        // Arrange
        var project = await _sut.CreateAsync("Custom-SCM mit lokalem Pfad", null, TestContext.Current.CancellationToken);

        // Act
        var repo = await _sut.AddRepositoryAsync(project.Id, "Softwareschmiede.CustomScm", new Dictionary<string, string>
        {
            ["RepositoryUrl"] = @"C:\repos\my-repo\"
        }, TestContext.Current.CancellationToken);

        // Assert
        repo.RepositoryName.Should().Be("my-repo");
    }

    /// <summary>AddRepositoryAsync schlägt fehl, wenn aus einer URL kein valider RepositoryName abgeleitet werden kann.</summary>
    [Fact]
    public async Task AddRepositoryAsync_ShouldThrow_WhenDerivedRepositoryNameIsEmpty_ForNonGitHubPlugin()
    {
        // Arrange
        var project = await _sut.CreateAsync("Custom-SCM mit nicht ableitbarem Namen", null, TestContext.Current.CancellationToken);

        // Act
        var act = () => _sut.AddRepositoryAsync(
            project.Id,
            "Softwareschmiede.CustomScm",
            new Dictionary<string, string>
            {
                ["RepositoryUrl"] = "https://github.com/"
            });

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*konnte kein RepositoryName ermittelt werden*");
    }

    /// <summary>AddRepositoryAsync bevorzugt einen expliziten RepositoryName gegenüber einer Ableitung.</summary>
    [Fact]
    public async Task AddRepositoryAsync_ShouldPreferExplicitRepositoryName_OverDerivedName_ForNonGitHubPlugin()
    {
        // Arrange
        var project = await _sut.CreateAsync("Custom-SCM mit Override-Namen", null, TestContext.Current.CancellationToken);

        // Act
        var repo = await _sut.AddRepositoryAsync(project.Id, "Softwareschmiede.CustomScm", new Dictionary<string, string>
        {
            ["RepositoryUrl"] = "https://github.com/owner/repo",
            ["RepositoryName"] = "override-name"
        }, TestContext.Current.CancellationToken);

        // Assert
        repo.RepositoryName.Should().Be("override-name");
    }

    /// <summary>RemoveRepositoryAsync entfernt ein Repository aus dem Projekt.</summary>
    [Fact]
    public async Task RemoveRepositoryAsync_ShouldRemoveRepository_WhenRepositoryExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt für Repository-Entfernung", null, TestContext.Current.CancellationToken);
        var repo = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/repo2", "test/repo2", ct: TestContext.Current.CancellationToken);

        // Act
        await _sut.RemoveRepositoryAsync(repo.Id, TestContext.Current.CancellationToken);

        // Assert
        var detail = await _sut.GetDetailAsync(project.Id, TestContext.Current.CancellationToken);
        detail!.Repositories.Should().BeEmpty();
    }

    /// <summary>SaveRepositoryStartKonfigurationAsync erstellt und persistiert eine neue Startkonfiguration.</summary>
    [Fact]
    public async Task SaveRepositoryStartConfigurationAsync_ShouldCreateConfiguration_WhenRepositoryExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit Startkonfiguration", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/start", "test/start", ct: TestContext.Current.CancellationToken);

        // Act
        var saved = await _sut.SaveRepositoryStartConfigurationAsync(repository.Id, " scripts/start.ps1 ", true, TestContext.Current.CancellationToken);

        // Assert
        saved.GitRepositoryId.Should().Be(repository.Id);
        saved.StartScriptRelativePath.Should().Be("scripts/start.ps1");
        saved.Active.Should().BeTrue();

        var persisted = await _sut.GetRepositoryStartConfigurationAsync(repository.Id, TestContext.Current.CancellationToken);
        persisted.Should().NotBeNull();
        persisted!.StartScriptRelativePath.Should().Be("scripts/start.ps1");
    }

    /// <summary>SaveRepositoryStartKonfigurationAsync aktualisiert eine bestehende Startkonfiguration statt eine neue anzulegen.</summary>
    [Fact]
    public async Task SaveRepositoryStartConfigurationAsync_ShouldUpdateExistingConfiguration_WhenAlreadyPresent()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit bestehender Konfiguration", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/start-existing", "test/start-existing", ct: TestContext.Current.CancellationToken);

        var first = await _sut.SaveRepositoryStartConfigurationAsync(repository.Id, "scripts/start.ps1", true, TestContext.Current.CancellationToken);

        // Act
        var updated = await _sut.SaveRepositoryStartConfigurationAsync(repository.Id, "scripts/updated.ps1", false, TestContext.Current.CancellationToken);

        // Assert
        updated.Id.Should().Be(first.Id);
        updated.StartScriptRelativePath.Should().Be("scripts/updated.ps1");
        updated.Active.Should().BeFalse();
    }

    /// <summary>SaveRepositoryWorkingDirectoryAsync erstellt eine neue Startkonfiguration mit dem angegebenen Arbeitsverzeichnis.</summary>
    [Fact]
    public async Task SaveRepositoryWorkingDirectoryAsync_ShouldCreateConfiguration_WhenRepositoryExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit Arbeitsverzeichnis", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/workdir", "test/workdir", ct: TestContext.Current.CancellationToken);

        // Act
        await _sut.SaveRepositoryWorkingDirectoryAsync(repository.Id, "backend", TestContext.Current.CancellationToken);

        // Assert
        var persisted = await _sut.GetRepositoryStartConfigurationAsync(repository.Id, TestContext.Current.CancellationToken);
        persisted.Should().NotBeNull();
        persisted!.WorkingDirectoryRelativePath.Should().Be("backend");
    }

    /// <summary>SaveRepositoryWorkingDirectoryAsync persistiert "." als null (Repository-Root).</summary>
    [Fact]
    public async Task SaveRepositoryWorkingDirectoryAsync_ShouldNormalizeDotToNull()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit Root-Arbeitsverzeichnis", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/workdir-root", "test/workdir-root", ct: TestContext.Current.CancellationToken);

        // Act
        await _sut.SaveRepositoryWorkingDirectoryAsync(repository.Id, "backend", TestContext.Current.CancellationToken);
        await _sut.SaveRepositoryWorkingDirectoryAsync(repository.Id, ".", TestContext.Current.CancellationToken);

        // Assert
        var persisted = await _sut.GetRepositoryStartConfigurationAsync(repository.Id, TestContext.Current.CancellationToken);
        persisted.Should().NotBeNull();
        persisted!.WorkingDirectoryRelativePath.Should().BeNull();
    }

    /// <summary>SaveRepositoryWorkingDirectoryAsync legt keine Startkonfiguration an, wenn Root ausgewählt ist und noch keine existiert.</summary>
    [Fact]
    public async Task SaveRepositoryWorkingDirectoryAsync_ShouldNotCreateConfiguration_WhenRootAndNoneExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt ohne Startkonfiguration bei Root", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/workdir-noop", "test/workdir-noop", ct: TestContext.Current.CancellationToken);

        // Act
        await _sut.SaveRepositoryWorkingDirectoryAsync(repository.Id, null, TestContext.Current.CancellationToken);

        // Assert
        var persisted = await _sut.GetRepositoryStartConfigurationAsync(repository.Id, TestContext.Current.CancellationToken);
        persisted.Should().BeNull();
    }

    /// <summary>SaveRepositoryWorkingDirectoryAsync lässt eine bestehende Startskript-Konfiguration unverändert.</summary>
    [Fact]
    public async Task SaveRepositoryWorkingDirectoryAsync_ShouldPreserveExistingStartScript()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit Startskript und Arbeitsverzeichnis", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/workdir-script", "test/workdir-script", ct: TestContext.Current.CancellationToken);
        await _sut.SaveRepositoryStartConfigurationAsync(repository.Id, "scripts/start.ps1", true, TestContext.Current.CancellationToken);

        // Act
        await _sut.SaveRepositoryWorkingDirectoryAsync(repository.Id, "backend", TestContext.Current.CancellationToken);

        // Assert
        var persisted = await _sut.GetRepositoryStartConfigurationAsync(repository.Id, TestContext.Current.CancellationToken);
        persisted.Should().NotBeNull();
        persisted!.StartScriptRelativePath.Should().Be("scripts/start.ps1");
        persisted.WorkingDirectoryRelativePath.Should().Be("backend");
    }

    /// <summary>GetRepositoryStartKonfigurationAsync gibt null zurück, wenn keine Konfiguration existiert.</summary>
    [Fact]
    public async Task GetRepositoryStartConfigurationAsync_ShouldReturnNull_WhenNoConfigurationExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt ohne Konfiguration", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/no-config", "test/no-config", ct: TestContext.Current.CancellationToken);

        // Act
        var result = await _sut.GetRepositoryStartConfigurationAsync(repository.Id, TestContext.Current.CancellationToken);

        // Assert
        result.Should().BeNull();
    }

    /// <summary>SaveRepositoryStartKonfigurationAsync validiert absoluten Skriptpfad.</summary>
    [Fact]
    public async Task SaveRepositoryStartConfigurationAsync_ShouldThrow_WhenScriptPathIsAbsolute()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit invalider Konfiguration", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/invalid", "test/invalid", ct: TestContext.Current.CancellationToken);
        var absolutePath = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "start.ps1");

        // Act
        var act = () => _sut.SaveRepositoryStartConfigurationAsync(
            repository.Id,
            absolutePath,
            true);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*relativ*");
    }

    /// <summary>SaveRepositoryInitialisierungskriptAsync erstellt und persistiert eine neue Initialisierungskonfiguration.</summary>
    [Fact]
    public async Task SaveRepositoryInitializationscriptAsync_ShouldCreateConfiguration_WhenRepositoryExists()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit Initialisierungskonfiguration", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/init", "test/init", ct: TestContext.Current.CancellationToken);

        // Act
        var saved = await _sut.SaveRepositoryInitializationScriptAsync(repository.Id, " scripts/init.ps1 ", TestContext.Current.CancellationToken);

        // Assert
        saved.Should().NotBeNull();
        saved!.GitRepositoryId.Should().Be(repository.Id);
        saved.InitializationScriptRelativePath.Should().Be("scripts/init.ps1");

        var persisted = await _sut.GetDetailAsync(project.Id, TestContext.Current.CancellationToken);
        var persistedRepository = persisted!.Repositories.Single(r => r.Id == repository.Id);
        persistedRepository.InitializationConfiguration.Should().NotBeNull();
        persistedRepository.InitializationConfiguration!.InitializationScriptRelativePath.Should().Be("scripts/init.ps1");
    }

    /// <summary>SaveRepositoryInitialisierungskriptAsync aktualisiert eine bestehende Initialisierungskonfiguration statt eine neue anzulegen.</summary>
    [Fact]
    public async Task SaveRepositoryInitializationscriptAsync_ShouldUpdateExistingConfiguration_WhenAlreadyPresent()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit bestehender Initialisierungskonfiguration", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/init-existing", "test/init-existing", ct: TestContext.Current.CancellationToken);

        var first = await _sut.SaveRepositoryInitializationScriptAsync(repository.Id, "scripts/init.ps1", TestContext.Current.CancellationToken);

        // Act
        var updated = await _sut.SaveRepositoryInitializationScriptAsync(repository.Id, "scripts/updated-init.ps1", TestContext.Current.CancellationToken);

        // Assert
        updated.Should().NotBeNull();
        updated!.Id.Should().Be(first!.Id);
        updated.InitializationScriptRelativePath.Should().Be("scripts/updated-init.ps1");
    }

    /// <summary>SaveRepositoryInitialisierungskriptAsync löscht eine bestehende Initialisierungskonfiguration bei null/Leerstring-Eingabe.</summary>
    /// <param name="emptyPath">Der zu übergebende leere/null-Pfad.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SaveRepositoryInitializationscriptAsync_ShouldDeleteExistingConfiguration_WhenPathIsNullOrEmpty(string? emptyPath)
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit zu löschender Initialisierungskonfiguration", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/init-delete", "test/init-delete", ct: TestContext.Current.CancellationToken);
        await _sut.SaveRepositoryInitializationScriptAsync(repository.Id, "scripts/init.ps1", TestContext.Current.CancellationToken);

        // Act
        var result = await _sut.SaveRepositoryInitializationScriptAsync(repository.Id, emptyPath, TestContext.Current.CancellationToken);

        // Assert
        result.Should().BeNull();

        var persisted = await _sut.GetDetailAsync(project.Id, TestContext.Current.CancellationToken);
        var persistedRepository = persisted!.Repositories.Single(r => r.Id == repository.Id);
        persistedRepository.InitializationConfiguration.Should().BeNull();
    }

    /// <summary>SaveRepositoryInitialisierungskriptAsync validiert absoluten Skriptpfad.</summary>
    [Fact]
    public async Task SaveRepositoryInitializationscriptAsync_ShouldThrow_WhenScriptPathIsAbsolute()
    {
        // Arrange
        var project = await _sut.CreateAsync("Projekt mit invalider Initialisierungskonfiguration", null, TestContext.Current.CancellationToken);
        var repository = await _sut.AddRepositoryAsync(project.Id, "GitHub", "https://github.com/test/init-invalid", "test/init-invalid", ct: TestContext.Current.CancellationToken);
        var absolutePath = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "init.ps1");

        // Act
        var act = () => _sut.SaveRepositoryInitializationScriptAsync(
            repository.Id,
            absolutePath);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*relativ*");
    }

    /// <summary>SaveRepositoryInitialisierungskriptAsync wirft InvalidOperationException bei unbekannter repositoryId.</summary>
    [Fact]
    public async Task SaveRepositoryInitializationscriptAsync_ShouldThrow_WhenRepositoryDoesNotExist()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();

        // Act
        var act = () => _sut.SaveRepositoryInitializationScriptAsync(nonExistentId, "scripts/init.ps1");

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*{nonExistentId}*");
    }

}
