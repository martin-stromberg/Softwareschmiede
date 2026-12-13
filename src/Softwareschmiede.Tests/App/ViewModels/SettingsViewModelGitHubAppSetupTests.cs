using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Unit-Tests der GitHub-App-Statusanzeige in den Remote-Übersichts-Einstellungen.</summary>
public sealed class SettingsViewModelGitHubAppSetupTests : IDisposable
{
    private readonly Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext _db;
    private readonly AppSettingService _settingService;
    private readonly Mock<IGitHubAppAdminService> _adminService = new();

    /// <summary>Erstellt die Testumgebung.</summary>
    public SettingsViewModelGitHubAppSetupTests()
    {
        _db = TestDbContextFactory.Create();
        _settingService = new AppSettingService(_db, NullLogger<AppSettingService>.Instance);
        _adminService.Setup(s => s.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(
                new GitHubAppAdminMigrationDiagnostics([], [])));
    }

    /// <inheritdoc/>
    public void Dispose() => _db.Dispose();

    /// <summary>Ein unvollständiger oder leerer serverseitiger Bestand aktiviert das Ausrufezeichen und erklärt den Zustand.</summary>
    [Fact]
    public async Task LoadAsync_IncompleteGitHubAppSetup_ShowsWarningState()
    {
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(
                new GitHubAppAdminConnectionsStatus(0, 0, 0, false, [])));
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsGitHubAppSetupIncomplete.Should().BeTrue();
        sut.GitHubAppSetupStatusText.Should().Contain("noch keine GitHub-App");
    }

    /// <summary>Ein vollständiger serverseitiger Bestand blendet das Ausrufezeichen aus.</summary>
    [Fact]
    public async Task LoadAsync_CompleteGitHubAppSetup_HidesWarningState()
    {
        var summary = new GitHubAppAdminConnectionSummary(
            Guid.NewGuid(), "App", 42, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true);
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(
                new GitHubAppAdminConnectionsStatus(1, 1, 0, true, [summary])));
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsGitHubAppSetupIncomplete.Should().BeFalse();
        sut.GitHubAppSetupStatusText.Should().Contain("vollständig");
    }

    /// <summary>Eine nicht migrierte App benennt die fehlende Berechtigung/das Abonnement und zeigt den manuellen Migrationsweg.</summary>
    [Fact]
    public async Task LoadAsync_UnmigratedGitHubApp_NamesMissingConfigurationAndManualPath()
    {
        var summary = new GitHubAppAdminConnectionSummary(
            Guid.NewGuid(), "Produktiv-App", 42, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true);
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(
                new GitHubAppAdminConnectionsStatus(1, 1, 0, true, [summary])));
        _adminService.Setup(s => s.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(
                new GitHubAppAdminMigrationDiagnostics(
                    [new GitHubAppAdminConnectionMigrationDiagnostics(
                        summary.Id,
                        summary.Name,
                        summary.AppId,
                        true,
                        "produktiv-app",
                        null,
                        true,
                        [new GitHubAppAdminMigrationEventTypeState(
                            "workflow_run",
                            false,
                            false,
                            false,
                            false,
                            ["Repository-Berechtigung Actions (read)", "Webhook-Abonnement Workflow runs"])])],
                    ["Registrierung öffnen.", "Speichern und genehmigen."])));
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.GitHubAppMigrationSummaryText.Should().Contain("noch nicht für alle erweiterten Ereignisse migriert");
        sut.GitHubAppMigrationEventItems.Should().ContainSingle();
        sut.GitHubAppMigrationEventItems[0].CanDeliver.Should().BeFalse();
        sut.GitHubAppMigrationEventItems[0].MissingText.Should().Contain("Actions (read)").And.Contain("Workflow runs");
        sut.IsGitHubAppMigrationManualVisible.Should().BeTrue();
        sut.GitHubAppMigrationManualText.Should().Contain("1. Registrierung öffnen.").And.Contain("2. Speichern");
    }

    /// <summary>Eine migrierte App wird eindeutig als migriert dargestellt und benötigt keinen Migrationsweg.</summary>
    [Fact]
    public async Task LoadAsync_MigratedGitHubApp_ShowsMigratedWithoutManualPath()
    {
        var summary = new GitHubAppAdminConnectionSummary(
            Guid.NewGuid(), "Produktiv-App", 42, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true);
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(
                new GitHubAppAdminConnectionsStatus(1, 1, 0, true, [summary])));
        _adminService.Setup(s => s.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(
                new GitHubAppAdminMigrationDiagnostics(
                    [new GitHubAppAdminConnectionMigrationDiagnostics(
                        summary.Id,
                        summary.Name,
                        summary.AppId,
                        true,
                        "produktiv-app",
                        null,
                        false,
                        [new GitHubAppAdminMigrationEventTypeState(
                            "workflow_run",
                            true,
                            true,
                            true,
                            true,
                            [])])],
                    ["Registrierung öffnen."])));
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.GitHubAppMigrationSummaryText.Should().Be("Die GitHub-App ist für alle erweiterten Ereignisse migriert und kann sie zustellen.");
        sut.GitHubAppMigrationEventItems.Should().ContainSingle(item => item.CanDeliver);
        sut.IsGitHubAppMigrationManualVisible.Should().BeFalse();
    }

    /// <summary>Ein nicht erreichbarer Server wird nicht fälschlich als unvollständige GitHub-App-Konfiguration markiert.</summary>
    [Fact]
    public async Task LoadAsync_StatusQueryFailure_DoesNotClaimIncompleteSetup()
    {
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(
                GitHubAppAdminErrorKind.ServerUnavailable,
                "Der Status-Server ist nicht erreichbar."));
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsGitHubAppSetupIncomplete.Should().BeFalse();
        sut.GitHubAppSetupStatusText.Should().Contain("nicht erreichbar");
    }

    /// <summary>Standard: Der bisherige Abruf ist gewählt, der Hinweis erklärt neutral und warnt nicht.</summary>
    [Fact]
    public async Task LoadAsync_DefaultObservationMode_NeutralHintWithoutWarning()
    {
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(
                GitHubAppAdminErrorKind.ServerUnavailable, "nicht erreichbar"));
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedObservationMode?.Mode.Should().Be(ScmObservationMode.InboxPull);
        sut.IsObservationModeWarning.Should().BeFalse();
        sut.ObservationModeHintText.Should().Contain("regelmäßig selbst ab");
    }

    /// <summary>GitHub-App-Modus mit bestätigt vollständiger Einrichtung erklärt die Abschaltung ohne Warnung.</summary>
    [Fact]
    public async Task LoadAsync_GitHubAppModeWithCompleteSetup_ExplainsDeactivatedPull()
    {
        await _settingService.SetScmObservationModeAsync(ScmObservationMode.GitHubApp, TestContext.Current.CancellationToken);
        var summary = new GitHubAppAdminConnectionSummary(
            Guid.NewGuid(), "App", 42, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true);
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(
                new GitHubAppAdminConnectionsStatus(1, 1, 0, true, [summary])));
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedObservationMode?.Mode.Should().Be(ScmObservationMode.GitHubApp);
        sut.IsObservationModeWarning.Should().BeFalse();
        sut.ObservationModeHintText.Should().Contain("abgeschaltet");
    }

    /// <summary>GitHub-App-Modus ohne bestätigte Einrichtung warnt verständlich, dass der Abruf aktiv bleibt.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoadAsync_GitHubAppModeWithoutConfirmedSetup_WarnsPullStaysActive(bool serverReachable)
    {
        await _settingService.SetScmObservationModeAsync(ScmObservationMode.GitHubApp, TestContext.Current.CancellationToken);
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(serverReachable
                ? GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(0, 0, 0, false, []))
                : GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(
                    GitHubAppAdminErrorKind.ServerUnavailable, "nicht erreichbar"));
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsObservationModeWarning.Should().BeTrue();
        sut.ObservationModeHintText.Should().Contain("noch nicht bestätigt");
        sut.ObservationModeHintText.Should().Contain("bleibt");
    }

    /// <summary>Die Auswahl in der Oberfläche aktualisiert den Hinweis sofort, ohne Serverrundreise.</summary>
    [Fact]
    public async Task SelectedObservationMode_Change_UpdatesHintImmediately()
    {
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(
                GitHubAppAdminErrorKind.ServerUnavailable, "nicht erreichbar"));
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.IsObservationModeWarning.Should().BeFalse();

        sut.SelectedObservationMode = ScmObservationModeOption.ForMode(ScmObservationMode.GitHubApp);

        sut.IsObservationModeWarning.Should().BeTrue();

        sut.SelectedObservationMode = ScmObservationModeOption.ForMode(ScmObservationMode.InboxPull);

        sut.IsObservationModeWarning.Should().BeFalse();
    }

    /// <summary>Die Modusauswahl wird mit den übrigen Einstellungen persistent gespeichert.</summary>
    [Fact]
    public async Task SaveAsync_PersistsObservationMode()
    {
        _adminService.Setup(s => s.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(
                GitHubAppAdminErrorKind.ServerUnavailable, "nicht erreichbar"));
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedObservationMode = ScmObservationModeOption.ForMode(ScmObservationMode.GitHubApp);

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        (await _settingService.GetScmObservationModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmObservationMode.GitHubApp);
    }

    private SettingsViewModel CreateSut()
    {
        var scopeMock = new Mock<IServiceScope>();
        var scopeFactoryMock = new Mock<IServiceScopeFactory>();
        var serviceProviderMock = new Mock<IServiceProvider>();
        scopeFactoryMock.Setup(f => f.CreateScope()).Returns(scopeMock.Object);
        scopeMock.Setup(s => s.ServiceProvider).Returns(serviceProviderMock.Object);
        serviceProviderMock.Setup(p => p.GetService(typeof(AppSettingService))).Returns(_settingService);
        var darkModeService = new DarkModeService(scopeFactoryMock.Object, NullLogger<DarkModeService>.Instance);
        var pluginManagerMock = new Mock<IPluginManager>();
        pluginManagerMock.Setup(m => m.GetIdePlugins()).Returns([]);
        pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var credentialStore = new InMemoryCredentialStore();

        return new SettingsViewModel(
            _settingService,
            new WorkingDirectorySettingsService(_db, NullLogger<WorkingDirectorySettingsService>.Instance),
            darkModeService,
            pluginManagerMock.Object,
            new PluginActivationService(_settingService, pluginManagerMock.Object, NullLogger<PluginActivationService>.Instance),
            new PluginSettingsService(credentialStore, NullLogger<PluginSettingsService>.Instance),
            new PromptTemplateService(_db, NullLogger<PromptTemplateService>.Instance),
            new ProjectService(_db, NullLogger<ProjectService>.Instance),
            NullLogger<SettingsViewModel>.Instance,
            new Mock<IDialogService>().Object,
            new Mock<IServiceProvider>().Object,
            new RemoteStatusConnectionInfo(),
            credentialStore,
            DatabasePathSettingsTestMocks.CreateConfigurationService(),
            DatabasePathSettingsTestMocks.CreateSwitchService(),
            Mock.Of<IApplicationRestartService>(),
            _adminService.Object);
    }
}
