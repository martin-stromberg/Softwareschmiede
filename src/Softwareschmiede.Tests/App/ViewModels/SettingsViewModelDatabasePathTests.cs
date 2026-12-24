using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Fokussierte Unit-Tests der Datenbankpfad-Validierung und -Orchestrierung im SettingsViewModel.</summary>
public sealed class SettingsViewModelDatabasePathTests : IDisposable
{
    private readonly SoftwareschmiedeDbContext _db;
    private readonly AppSettingService _settingService;
    private readonly WorkingDirectorySettingsService _workingDirectoryService;
    private readonly DarkModeService _darkModeService;
    private readonly Mock<IPluginManager> _pluginManagerMock;
    private readonly PluginActivationService _pluginActivationService;
    private readonly InMemoryCredentialStoreForSettings _credentialStore;
    private readonly PluginSettingsService _pluginSettingsService;
    private readonly PromptTemplateService _promptTemplatesService;

    /// <summary>Initialisiert die test-spezifischen In-Memory-Abhängigkeiten.</summary>
    public SettingsViewModelDatabasePathTests()
    {
        _db = TestDbContextFactory.Create();
        _settingService = new AppSettingService(_db, NullLogger<AppSettingService>.Instance);
        _workingDirectoryService = new WorkingDirectorySettingsService(_db, NullLogger<WorkingDirectorySettingsService>.Instance);

        var scopeMock = new Mock<IServiceScope>();
        var scopeFactoryMock = new Mock<IServiceScopeFactory>();
        var serviceProviderMock = new Mock<IServiceProvider>();
        scopeFactoryMock.Setup(f => f.CreateScope()).Returns(scopeMock.Object);
        scopeMock.Setup(s => s.ServiceProvider).Returns(serviceProviderMock.Object);
        serviceProviderMock.Setup(p => p.GetService(typeof(AppSettingService))).Returns(_settingService);

        _darkModeService = new DarkModeService(scopeFactoryMock.Object, NullLogger<DarkModeService>.Instance);
        _pluginManagerMock = new Mock<IPluginManager>();
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetIdePlugins()).Returns([]);
        _pluginActivationService = new PluginActivationService(_settingService, _pluginManagerMock.Object, NullLogger<PluginActivationService>.Instance);
        _credentialStore = new InMemoryCredentialStoreForSettings();
        _pluginSettingsService = new PluginSettingsService(_credentialStore, NullLogger<PluginSettingsService>.Instance);
        _promptTemplatesService = new PromptTemplateService(_db, NullLogger<PromptTemplateService>.Instance);
    }

    /// <inheritdoc/>
    public void Dispose() => _db.Dispose();

    private SettingsViewModel CreateSut(
        Mock<IDatabasePathConfigurationService> configurationServiceMock,
        Mock<IDatabasePathSwitchService> switchServiceMock,
        Mock<IDialogService> dialogServiceMock,
        Mock<IApplicationRestartService> restartServiceMock)
        => new(
            _settingService,
            _workingDirectoryService,
            _darkModeService,
            _pluginManagerMock.Object,
            _pluginActivationService,
            _pluginSettingsService,
            _promptTemplatesService,
            new ProjectService(_db, NullLogger<ProjectService>.Instance),
            NullLogger<SettingsViewModel>.Instance,
            dialogServiceMock.Object,
            new Mock<IServiceProvider>().Object,
            new RemoteStatusConnectionInfo(),
            _credentialStore,
            configurationServiceMock.Object,
            switchServiceMock.Object,
            restartServiceMock.Object);

    private static Mock<IDatabasePathConfigurationService> CreateConfigurationServiceMock(DatabasePathConfiguration? configuration = null)
    {
        var mock = new Mock<IDatabasePathConfigurationService>();
        mock.Setup(s => s.Load()).Returns(() => configuration ?? new DatabasePathConfiguration());
        mock.Setup(s => s.GetEffectiveDatabasePath()).Returns(@"C:\test\softwareschmiede.db");
        return mock;
    }

    private static Mock<IDatabasePathSwitchService> CreateSwitchServiceMock(DatabasePathSwitchResult result)
    {
        var mock = new Mock<IDatabasePathSwitchService>();
        mock.Setup(s => s.PrepareSwitchAsync(
                It.IsAny<DatabasePathMode>(),
                It.IsAny<string?>(),
                It.IsAny<Func<Task<DatabaseCopyDecision>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);
        return mock;
    }

    private static async Task ExecuteSaveAsync(SettingsViewModel sut)
        => await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

    /// <summary>Syntaktische Validierung der benutzerseitigen Pfadeingabe — der Wechsel-Service darf bei Fehlern nicht aufgerufen werden.</summary>
    [Theory]
    [InlineData(null, "Pflichtfeld")]
    [InlineData("", "Pflichtfeld")]
    [InlineData("   ", "Pflichtfeld")]
    [InlineData("relativ\\daten.db", "absoluter Pfad")]
    [InlineData("C:\\daten\\invalid|.db", "nicht erlaubt")]
    [InlineData("C:\\daten\\neu*.db", "Dateiname")]
    [InlineData("C:\\daten\\neu?.db", "Dateiname")]
    [InlineData("C:\\daten\\CON.db", "reserviert")]
    [InlineData("C:\\daten\\database.sqlite", "Endung")]
    public async Task SaveAsync_ShouldRejectSyntacticallyInvalidCustomDatabasePath(string? path, string expectedMessagePart)
    {
        var configurationServiceMock = CreateConfigurationServiceMock();
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange });
        var dialogServiceMock = new Mock<IDialogService>();
        var restartServiceMock = new Mock<IApplicationRestartService>();
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = path;

        await ExecuteSaveAsync(sut);

        sut.ErrorMessage.Should().Contain(expectedMessagePart);
        sut.SuccessMessage.Should().BeNull();
        switchServiceMock.Verify(
            s => s.PrepareSwitchAsync(
                It.IsAny<DatabasePathMode>(),
                It.IsAny<string?>(),
                It.IsAny<Func<Task<DatabaseCopyDecision>>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>Nicht definierte Umgebungsvariablen werden nach der Expansion erkannt und mit einer
    /// spezifischen Meldung abgelehnt, statt still als literaler Verzeichnisname verwendet zu werden.</summary>
    [Fact]
    public async Task SaveAsync_ShouldRejectUnexpandedEnvironmentVariable_InCustomDatabasePath()
    {
        const string variableName = "SWS_DB_PATH_UNITTEST_UNDEFINED";
        var previousValue = Environment.GetEnvironmentVariable(variableName);
        Environment.SetEnvironmentVariable(variableName, null);
        try
        {
            var configurationServiceMock = CreateConfigurationServiceMock();
            var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange });
            var dialogServiceMock = new Mock<IDialogService>();
            var restartServiceMock = new Mock<IApplicationRestartService>();
            var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
            sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
            sut.CustomDatabasePath = $@"C:\%{variableName}%\daten\softwareschmiede.db";

            await ExecuteSaveAsync(sut);

            sut.ErrorMessage.Should().Contain("Umgebungsvariable").And.Contain($"%{variableName}%");
            sut.SuccessMessage.Should().BeNull();
            switchServiceMock.Verify(
                s => s.PrepareSwitchAsync(
                    It.IsAny<DatabasePathMode>(),
                    It.IsAny<string?>(),
                    It.IsAny<Func<Task<DatabaseCopyDecision>>>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variableName, previousValue);
        }
    }

    /// <summary>Ein einzelnes Prozentzeichen ohne vollständiges Variablenmuster bleibt ein legitimer
    /// Bestandteil eines Verzeichnisnamens und wird nicht als unauflösbare Variable gewertet.</summary>
    [Fact]
    public async Task SaveAsync_ShouldAcceptSinglePercentSignWithoutVariablePattern()
    {
        var configurationServiceMock = CreateConfigurationServiceMock();
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange });
        var dialogServiceMock = new Mock<IDialogService>();
        var restartServiceMock = new Mock<IApplicationRestartService>();
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = @"C:\daten\100%\softwareschmiede.db";

        await ExecuteSaveAsync(sut);

        sut.ErrorMessage.Should().BeNull();
        switchServiceMock.Verify(
            s => s.PrepareSwitchAsync(
                DatabasePathMode.Custom,
                @"C:\daten\100%\softwareschmiede.db",
                It.IsAny<Func<Task<DatabaseCopyDecision>>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>Umgebungsvariablen im Pfad werden vor Validierung und Persistenz-Übergabe expandiert.</summary>
    [Fact]
    public async Task SaveAsync_ShouldExpandEnvironmentVariables_InCustomDatabasePath()
    {
        const string variableName = "SWS_DB_PATH_UNITTEST_ROOT";
        var root = Path.Combine(Path.GetTempPath(), "sws-dbpath-unit-" + Guid.NewGuid().ToString("N"));
        var previousValue = Environment.GetEnvironmentVariable(variableName);
        Environment.SetEnvironmentVariable(variableName, root);
        try
        {
            var configurationServiceMock = CreateConfigurationServiceMock();
            var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange });
            var dialogServiceMock = new Mock<IDialogService>();
            var restartServiceMock = new Mock<IApplicationRestartService>();
            var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
            sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
            sut.CustomDatabasePath = $"%{variableName}%\\daten\\softwareschmiede.db";
            var expectedPath = Path.Combine(root, "daten", "softwareschmiede.db");

            await ExecuteSaveAsync(sut);

            sut.ErrorMessage.Should().BeNull();
            sut.CustomDatabasePath.Should().Be(expectedPath);
            switchServiceMock.Verify(
                s => s.PrepareSwitchAsync(
                    DatabasePathMode.Custom,
                    expectedPath,
                    It.IsAny<Func<Task<DatabaseCopyDecision>>>(),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variableName, previousValue);
        }
    }

    /// <summary>Bei „Jetzt neu starten?“ → Ja wird der echte Neustart-Service aufgerufen.</summary>
    [Fact]
    public async Task SaveAsync_ShouldRestart_WhenRestartRequiredAndUserConfirms()
    {
        var configurationServiceMock = CreateConfigurationServiceMock();
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.RestartRequired });
        var dialogServiceMock = new Mock<IDialogService>();
        dialogServiceMock.Setup(d => d.ConfirmDialog(It.IsAny<string>(), "Neustart erforderlich")).Returns(true);
        var restartServiceMock = new Mock<IApplicationRestartService>();
        restartServiceMock.Setup(r => r.Restart()).Returns(true);
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = @"C:\daten\neu.db";

        await ExecuteSaveAsync(sut);

        restartServiceMock.Verify(r => r.Restart(), Times.Once);
        sut.ErrorMessage.Should().BeNull();
    }

    /// <summary>Bei „Jetzt neu starten?“ → Nein bleibt die Konfiguration gespeichert; der Wechsel wirkt beim nächsten regulären Start.</summary>
    [Fact]
    public async Task SaveAsync_ShouldNotRestart_WhenUserChoosesLaterRestart()
    {
        var configurationServiceMock = CreateConfigurationServiceMock();
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.RestartRequired });
        var dialogServiceMock = new Mock<IDialogService>();
        dialogServiceMock.Setup(d => d.ConfirmDialog(It.IsAny<string>(), "Neustart erforderlich")).Returns(false);
        var restartServiceMock = new Mock<IApplicationRestartService>();
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = @"C:\daten\neu.db";

        await ExecuteSaveAsync(sut);

        restartServiceMock.Verify(r => r.Restart(), Times.Never);
        sut.ErrorMessage.Should().BeNull();
        sut.SuccessMessage.Should().Be("Einstellungen gespeichert. Der neue Datenbankpfad wird beim nächsten Start der Anwendung wirksam.");
    }

    /// <summary>InvalidTarget/SaveFailed zeigen die benutzerfreundliche Service-Meldung ohne Neustart.</summary>
    [Theory]
    [InlineData(DatabasePathSwitchStatus.InvalidTarget)]
    [InlineData(DatabasePathSwitchStatus.SaveFailed)]
    public async Task SaveAsync_ShouldShowErrorWithoutRestart_WhenSwitchFails(DatabasePathSwitchStatus status)
    {
        var configurationServiceMock = CreateConfigurationServiceMock();
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult
        {
            Status = status,
            ErrorMessage = "Der Speicherort kann nicht verwendet werden.",
            TechnicalDetails = "technische Details für das Log"
        });
        var dialogServiceMock = new Mock<IDialogService>();
        var restartServiceMock = new Mock<IApplicationRestartService>();
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = @"C:\daten\neu.db";

        await ExecuteSaveAsync(sut);

        sut.ErrorMessage.Should().Be("Der Speicherort kann nicht verwendet werden.");
        sut.SuccessMessage.Should().BeNull();
        restartServiceMock.Verify(r => r.Restart(), Times.Never);
        dialogServiceMock.Verify(d => d.ConfirmDialog(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    /// <summary>Cancel stellt die Datenbankpfad-Felder auf den gespeicherten Stand zurück und präzisiert die Erfolgsmeldung.</summary>
    [Fact]
    public async Task SaveAsync_ShouldRestoreSavedDatabasePathFields_WhenCopyDecisionIsCancelled()
    {
        var savedConfiguration = new DatabasePathConfiguration
        {
            Mode = DatabasePathMode.Custom,
            CustomPath = @"C:\daten\gespeichert.db"
        };
        var configurationServiceMock = CreateConfigurationServiceMock(savedConfiguration);
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.Cancelled });
        var dialogServiceMock = new Mock<IDialogService>();
        var restartServiceMock = new Mock<IApplicationRestartService>();
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = @"C:\daten\neu.db";

        await ExecuteSaveAsync(sut);

        sut.SelectedDatabasePathMode?.Mode.Should().Be(DatabasePathMode.Custom);
        sut.CustomDatabasePath.Should().Be(savedConfiguration.CustomPath);
        sut.ErrorMessage.Should().BeNull();
        sut.SuccessMessage.Should().Be("Einstellungen gespeichert. Der Datenbankpfad wurde nicht geändert.");
        restartServiceMock.Verify(r => r.Restart(), Times.Never);
    }

    /// <summary>Schlägt der Prozessstart des Neustarts fehl, erhält der Anwender eine manuelle Handlungsanweisung.</summary>
    [Fact]
    public async Task SaveAsync_ShouldShowManualRestartHint_WhenRestartFails()
    {
        var configurationServiceMock = CreateConfigurationServiceMock();
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.RestartRequired });
        var dialogServiceMock = new Mock<IDialogService>();
        dialogServiceMock.Setup(d => d.ConfirmDialog(It.IsAny<string>(), "Neustart erforderlich")).Returns(true);
        var restartServiceMock = new Mock<IApplicationRestartService>();
        restartServiceMock.Setup(r => r.Restart()).Returns(false);
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = @"C:\daten\neu.db";

        await ExecuteSaveAsync(sut);

        sut.ErrorMessage.Should().Contain("manuell neu");
        sut.SuccessMessage.Should().BeNull();
    }

    /// <summary>Umgebungsvariablen mit Nicht-Wort-Zeichen (z. B. Klammern wie in %ProgramFiles(x86)%)
    /// werden nach der Expansion ebenso als unauflösbar erkannt wie einfache Namen — ein Tippfehler
    /// darf nicht still als literales Verzeichnis enden.</summary>
    [Fact]
    public async Task SaveAsync_ShouldRejectUnexpandedEnvironmentVariable_WithParenthesesInName()
    {
        const string variableName = "SWS-DB-PATH-UNITTEST-UNDEF(x86)";
        var previousValue = Environment.GetEnvironmentVariable(variableName);
        Environment.SetEnvironmentVariable(variableName, null);
        try
        {
            var configurationServiceMock = CreateConfigurationServiceMock();
            var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange });
            var dialogServiceMock = new Mock<IDialogService>();
            var restartServiceMock = new Mock<IApplicationRestartService>();
            var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
            sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
            sut.CustomDatabasePath = $@"C:\%{variableName}%\daten\softwareschmiede.db";

            await ExecuteSaveAsync(sut);

            sut.ErrorMessage.Should().Contain("Umgebungsvariable").And.Contain($"%{variableName}%");
            switchServiceMock.Verify(
                s => s.PrepareSwitchAsync(
                    It.IsAny<DatabasePathMode>(),
                    It.IsAny<string?>(),
                    It.IsAny<Func<Task<DatabaseCopyDecision>>>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variableName, previousValue);
        }
    }

    /// <summary>Mehrere unauflösbare Variablenmuster in einem Pfad werden erkannt; die Meldung nennt den ersten Treffer.</summary>
    [Fact]
    public async Task SaveAsync_ShouldRejectMultipleUnexpandedEnvironmentVariables()
    {
        var configurationServiceMock = CreateConfigurationServiceMock();
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange });
        var dialogServiceMock = new Mock<IDialogService>();
        var restartServiceMock = new Mock<IApplicationRestartService>();
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = @"C:\%SWS_UNDEF_AA%\%SWS_UNDEF_BB%\softwareschmiede.db";

        await ExecuteSaveAsync(sut);

        sut.ErrorMessage.Should().Contain("Umgebungsvariable").And.Contain("%SWS_UNDEF_AA%");
        switchServiceMock.Verify(
            s => s.PrepareSwitchAsync(
                It.IsAny<DatabasePathMode>(),
                It.IsAny<string?>(),
                It.IsAny<Func<Task<DatabaseCopyDecision>>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>Die Validierungsmeldung ungültiger Dateinamen-Zeichen nennt das beanstandete Zeichen
    /// und eine konkrete Korrekturanweisung, damit Laien ohne Raten handeln können.</summary>
    [Fact]
    public async Task SaveAsync_ShouldNameInvalidCharacterInErrorMessage()
    {
        var configurationServiceMock = CreateConfigurationServiceMock();
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange });
        var dialogServiceMock = new Mock<IDialogService>();
        var restartServiceMock = new Mock<IApplicationRestartService>();
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = @"C:\daten\neu?.db";

        await ExecuteSaveAsync(sut);

        sut.ErrorMessage.Should().Contain("„?“").And.Contain("nicht erlaubt");
    }

    /// <summary>Ein existierendes Verzeichnis am Zielpfad wird bereits in der UI-Validierung abgelehnt —
    /// dort kann niemals eine Datenbankdatei entstehen.</summary>
    [Fact]
    public async Task SaveAsync_ShouldRejectCustomDatabasePath_WhenTargetIsExistingDirectory()
    {
        using var temp = new TempDirectory();
        var directoryAsTarget = Path.Combine(temp.Path, "ziel.db");
        Directory.CreateDirectory(directoryAsTarget);

        var configurationServiceMock = CreateConfigurationServiceMock();
        var switchServiceMock = CreateSwitchServiceMock(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange });
        var dialogServiceMock = new Mock<IDialogService>();
        var restartServiceMock = new Mock<IApplicationRestartService>();
        var sut = CreateSut(configurationServiceMock, switchServiceMock, dialogServiceMock, restartServiceMock);
        sut.SelectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Custom);
        sut.CustomDatabasePath = directoryAsTarget;

        await ExecuteSaveAsync(sut);

        sut.ErrorMessage.Should().Contain("Verzeichnis");
        switchServiceMock.Verify(
            s => s.PrepareSwitchAsync(
                It.IsAny<DatabasePathMode>(),
                It.IsAny<string?>(),
                It.IsAny<Func<Task<DatabaseCopyDecision>>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
