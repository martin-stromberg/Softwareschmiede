using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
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
