using System.Diagnostics;
using System.Globalization;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.App.Views;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Application.Services.Updates;
using Softwareschmiede.Domain.Abstractions;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Tests.Helpers;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Unit-Tests für SettingsViewModel.</summary>
public sealed class SettingsViewModelTests : IDisposable
{
    private readonly Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext _db;
    private readonly AppSettingService _settingService;
    private readonly WorkingDirectorySettingsService _workingDirectoryService;
    private readonly DarkModeService _darkModeService;
    private readonly Mock<IPluginManager> _pluginManagerMock;
    private readonly PluginActivationService _pluginActivationService;
    private readonly InMemoryCredentialStoreForSettings _credentialStore;
    private readonly PluginSettingsService _pluginSettingsService;
    private readonly PromptTemplateService _promptTemplatesService;

    /// <summary>SettingsViewModelTests.</summary>
    public SettingsViewModelTests()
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
        _pluginManagerMock.Setup(m => m.GetIdePlugins()).Returns([]);
        _pluginActivationService = new PluginActivationService(_settingService, _pluginManagerMock.Object, NullLogger<PluginActivationService>.Instance);
        _credentialStore = new InMemoryCredentialStoreForSettings();
        _pluginSettingsService = new PluginSettingsService(_credentialStore, NullLogger<PluginSettingsService>.Instance);
        _promptTemplatesService = new PromptTemplateService(_db, NullLogger<PromptTemplateService>.Instance);
    }

    /// <summary>Dispose.</summary>
    public void Dispose() => _db.Dispose();

    private SettingsViewModel CreateSut(
        ScmProcessingModeService? processingModeService = null,
        OrchestrationPromptService? orchestrationPromptService = null,
        IOrchestrationPluginCertificationService? orchestrationPluginCertificationService = null,
        SmartOrchestrationRuntimeStatus? smartOrchestrationRuntimeStatus = null) =>
        new(
            _settingService,
            _workingDirectoryService,
            _darkModeService,
            _pluginManagerMock.Object,
            _pluginActivationService,
            _pluginSettingsService,
            _promptTemplatesService,
            new ProjectService(_db, NullLogger<ProjectService>.Instance),
            NullLogger<SettingsViewModel>.Instance,
            new Mock<IDialogService>().Object,
            new Mock<IServiceProvider>().Object,
            new RemoteStatusConnectionInfo(),
            _credentialStore,
            DatabasePathSettingsTestMocks.CreateConfigurationService(),
            DatabasePathSettingsTestMocks.CreateSwitchService(),
            Mock.Of<IApplicationRestartService>(),
            processingModeService: processingModeService,
            orchestrationPromptService: orchestrationPromptService,
            orchestrationPluginCertificationService: orchestrationPluginCertificationService,
            smartOrchestrationRuntimeStatus: smartOrchestrationRuntimeStatus);

    private static Mock<IGitPlugin> CreateScmPluginMock(string pluginName, IReadOnlyList<PluginSettingGroup>? groups = null)
    {
        var mock = new Mock<IGitPlugin>();
        mock.Setup(p => p.PluginName).Returns(pluginName);
        mock.Setup(p => p.PluginPrefix).Returns(pluginName.ToLowerInvariant());
        mock.Setup(p => p.PluginType).Returns(PluginType.SourceCodeManagement);
        mock.Setup(p => p.GetSettingGroups()).Returns(groups ?? []);
        return mock;
    }

    private static Mock<IAiPlugin> CreateAiPluginMock(
        string pluginName,
        IReadOnlyList<PluginSettingGroup>? groups = null,
        string? pluginPrefix = null)
    {
        var mock = new Mock<IAiPlugin>();
        mock.Setup(p => p.PluginName).Returns(pluginName);
        mock.Setup(p => p.PluginPrefix).Returns(pluginPrefix ?? pluginName.ToLowerInvariant());
        mock.Setup(p => p.PluginType).Returns(PluginType.DevelopmentAutomation);
        mock.Setup(p => p.GetSettingGroups()).Returns(groups ?? []);
        return mock;
    }

    /// <summary>ScmPluginSelectedCommand lädt Setting-Groups des ausgewählten SCM-Plugins und füllt SelectedPluginSettings.</summary>
    [Fact]
    public async Task ScmPluginSelectedCommand_LoadsSettingsGroups_ForSelectedPlugin()
    {
        var field = new PluginSettingField("token", "Token", PluginSettingFieldType.Secret);
        var group = new PluginSettingGroup("Authentifizierung", [field]);
        var plugin = CreateScmPluginMock("GitHub", [group]).Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([plugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.ScmPluginSelectedCommand.Execute(plugin);

        sut.SelectedPluginSettings.Should().HaveCount(1);
        sut.SelectedPluginSettings[0].GroupName.Should().Be("Authentifizierung");
        sut.SelectedPluginSettings[0].Entries.Should().HaveCount(1);
        sut.SelectedPluginSettings[0].Entries[0].Field.Key.Should().Be("token");
    }

    /// <summary>ScmPluginSelectedCommand lädt alle Felder verschiedener Typen korrekt.</summary>
    [Fact]
    public async Task ScmPluginSelectedCommand_WithMultipleFields_LoadsAllValues()
    {
        var fields = new PluginSettingField[]
        {
            new("url", "URL", PluginSettingFieldType.Url),
            new("port", "Port", PluginSettingFieldType.Integer),
            new("aktiv", "Aktiv", PluginSettingFieldType.Boolean),
        };
        var group = new PluginSettingGroup("Verbindung", fields);
        var plugin = CreateScmPluginMock("GitLab", [group]).Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([plugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.ScmPluginSelectedCommand.Execute(plugin);

        sut.SelectedPluginSettings[0].Entries.Should().HaveCount(3);
        sut.SelectedPluginSettings[0].Entries[0].FieldType.Should().Be(PluginSettingFieldType.Url);
        sut.SelectedPluginSettings[0].Entries[1].FieldType.Should().Be(PluginSettingFieldType.Integer);
        sut.SelectedPluginSettings[0].Entries[2].FieldType.Should().Be(PluginSettingFieldType.Boolean);
    }

    /// <summary>KiPluginSelectedCommand lädt Setting-Groups des ausgewählten KI-Plugins und füllt SelectedPluginSettings.</summary>
    [Fact]
    public async Task AiPluginSelectedCommand_LoadsSettingsGroups_ForSelectedPlugin()
    {
        var field = new PluginSettingField("model", "Modell", PluginSettingFieldType.Text);
        var group = new PluginSettingGroup("Modell-Konfiguration", [field]);
        var plugin = CreateAiPluginMock("Claude", [group]).Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([plugin]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.AiPluginSelectedCommand.Execute(plugin);

        // Neben den Plugin-Gruppen enthält die Auswahl die hostseitige Gruppe
        // "Ausführungsbegrenzung" mit dem ParallelLimit-Feld (Issue 410).
        sut.SelectedPluginSettings.Should().HaveCount(2);
        sut.SelectedPluginSettings[0].GroupName.Should().Be("Modell-Konfiguration");
        sut.SelectedPluginSettings[0].Entries[0].Field.Key.Should().Be("model");
        sut.SelectedPluginSettings[1].GroupName.Should().Be("Ausführungsbegrenzung");
        sut.SelectedPluginSettings[1].Entries[0].Field.Key.Should().Be("ParallelLimit");
    }

    /// <summary>LadenAsync lädt die gespeicherten Default-Plugins. Die Settings selbst werden erst nach Auswahl eines Eintrags im Plugins-Register geladen (SelectedPluginSettings).</summary>
    [Fact]
    public async Task LoadAsync_LoadsDefaultPlugins()
    {
        var field = new PluginSettingField("token", "Token", PluginSettingFieldType.Secret);
        var group = new PluginSettingGroup("Auth", [field]);
        var scmPlugin = CreateScmPluginMock("GitHub", [group]).Object;
        var aiPlugin = CreateAiPluginMock("Claude").Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([scmPlugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([aiPlugin]);
        await _settingService.SetSettingAsync(AppSettingService.DefaultScmPluginKey, "GitHub", TestContext.Current.CancellationToken);
        await _settingService.SetSettingAsync(AppSettingService.DefaultAiPluginKey, "Claude", TestContext.Current.CancellationToken);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.DefaultScmPlugin.Should().Be(scmPlugin);
        sut.DefaultAiPlugin.Should().Be("Claude");
    }

    /// <summary>LadenAsync verwendet erstes Plugin als Fallback, wenn der gespeicherte Name nicht existiert.</summary>
    [Fact]
    public async Task LoadAsync_UsesFirstPlugin_WhenSavedNameNotExists()
    {
        var scmPlugin = CreateScmPluginMock("GitHub").Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([scmPlugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        await _settingService.SetSettingAsync(AppSettingService.DefaultScmPluginKey, "NichtExistierendesPlugin", TestContext.Current.CancellationToken);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.DefaultScmPlugin.Should().Be(scmPlugin);
    }

    /// <summary>SpeichernAsync speichert DefaultScmPlugin Name und alle SCM-Einstellungswerte.</summary>
    [Fact]
    public async Task SaveAsync_SavesDefaultPlugins_And_SettingsvaluesForScm()
    {
        var field = new PluginSettingField("api_key", "API Key", PluginSettingFieldType.Secret);
        var group = new PluginSettingGroup("Auth", [field]);
        var scmPlugin = CreateScmPluginMock("GitHub", [group]).Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([scmPlugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.ScmPluginSelectedCommand.Execute(scmPlugin);

        sut.SelectedPluginSettings[0].Entries[0].Value = "mein-token";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        var savedValue = _pluginSettingsService.GetValue(scmPlugin, field);
        savedValue.Should().Be("mein-token");

        var savedPlugin = await _settingService.GetSettingAsync(AppSettingService.DefaultScmPluginKey, TestContext.Current.CancellationToken);
        savedPlugin.Should().Be("GitHub");
    }

    /// <summary>SpeichernAsync speichert DefaultAiPlugin Name und alle KI-Einstellungswerte.</summary>
    [Fact]
    public async Task SaveAsync_SavesDefaultPlugins_And_SettingsvaluesForAi()
    {
        var field = new PluginSettingField("model", "Modell", PluginSettingFieldType.Text);
        var group = new PluginSettingGroup("Konfiguration", [field]);
        var aiPlugin = CreateAiPluginMock("Claude", [group]).Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([aiPlugin]);
        await _settingService.SetSettingAsync(AppSettingService.DefaultAiPluginKey, "Claude", TestContext.Current.CancellationToken);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.AiPluginSelectedCommand.Execute(aiPlugin);

        sut.SelectedPluginSettings[0].Entries[0].Value = "claude-opus";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        var savedValue = _pluginSettingsService.GetValue(aiPlugin, field);
        savedValue.Should().Be("claude-opus");
    }

    /// <summary>Codex-CommandLineParameters übernehmen keinen automatischen Default als Anwenderwert.</summary>
    [Fact]
    public async Task SaveAsync_PersistedNoCodexCommandLineDefault_WhenNoUservalueExists()
    {
        var field = new PluginSettingField(
            "CommandLineParameters",
            "Kommandozeilenparameter",
            PluginSettingFieldType.CommandLineParameters,
            DefaultValue: "--auto-default");
        var group = new PluginSettingGroup("CLI-Konfiguration", [field]);
        var aiPlugin = CreateAiPluginMock("Codex CLI", [group], "Softwareschmiede.Codex").Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([aiPlugin]);
        await _settingService.SetSettingAsync(AppSettingService.DefaultAiPluginKey, "Codex CLI", TestContext.Current.CancellationToken);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.AiPluginSelectedCommand.Execute(aiPlugin);

        sut.SelectedPluginSettings[0].Entries[0].Value.Should().BeEmpty();

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        _credentialStore.GetCredential("Softwareschmiede.Codex.CommandLineParameters").Should().BeEmpty();
    }

    /// <summary>Anwenderdefinierte Codex-CommandLineParameters bleiben nach Speichern und Neuladen unverändert.</summary>
    [Fact]
    public async Task SaveAsync_ReceivesChangedCodexCommandLineParameter()
    {
        var field = new PluginSettingField(
            "CommandLineParameters",
            "Kommandozeilenparameter",
            PluginSettingFieldType.CommandLineParameters,
            DefaultValue: "--auto-default");
        var group = new PluginSettingGroup("CLI-Konfiguration", [field]);
        var aiPlugin = CreateAiPluginMock("Codex CLI", [group], "Softwareschmiede.Codex").Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([aiPlugin]);
        await _settingService.SetSettingAsync(AppSettingService.DefaultAiPluginKey, "Codex CLI", TestContext.Current.CancellationToken);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.AiPluginSelectedCommand.Execute(aiPlugin);
        sut.SelectedPluginSettings[0].Entries[0].Value = "--user-choice --model custom";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.AiPluginSelectedCommand.Execute(aiPlugin);

        _credentialStore.GetCredential("Softwareschmiede.Codex.CommandLineParameters")
            .Should().Be("--user-choice --model custom");
        sut.SelectedPluginSettings[0].Entries[0].Value.Should().Be("--user-choice --model custom");
    }

    /// <summary>Entfernte Codex-CommandLineParameters bleiben leer und fallen nicht auf Defaults zurück.</summary>
    [Fact]
    public async Task SaveAsync_ReceivesEmptyCodexCommandLineParameter_AfterRemoval()
    {
        var field = new PluginSettingField(
            "CommandLineParameters",
            "Kommandozeilenparameter",
            PluginSettingFieldType.CommandLineParameters,
            DefaultValue: "--auto-default");
        var group = new PluginSettingGroup("CLI-Konfiguration", [field]);
        var aiPlugin = CreateAiPluginMock("Codex CLI", [group], "Softwareschmiede.Codex").Object;
        _credentialStore.SetCredential("Softwareschmiede.Codex.CommandLineParameters", "--auto-old");
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([aiPlugin]);
        await _settingService.SetSettingAsync(AppSettingService.DefaultAiPluginKey, "Codex CLI", TestContext.Current.CancellationToken);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.AiPluginSelectedCommand.Execute(aiPlugin);
        sut.SelectedPluginSettings[0].Entries[0].Value = string.Empty;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.AiPluginSelectedCommand.Execute(aiPlugin);

        _credentialStore.GetCredential("Softwareschmiede.Codex.CommandLineParameters").Should().BeEmpty();
        sut.SelectedPluginSettings[0].Entries[0].Value.Should().BeEmpty();
    }

    /// <summary>Der Hilfebutton verwendet das aktuell ausgewählte CLI-Plugin und nicht das gespeicherte Default-KI-Plugin.</summary>
    [Fact]
    public async Task HelpButtonResolver_UsesSelectedCliPlugin_InsteadDefaultAiPlugin()
    {
        var defaultPlugin = new TestCliPlugin("Codex CLI", "Softwareschmiede.Codex");
        var selectedPlugin = new TestCliPlugin("Devin CLI", "Softwareschmiede.Devin");
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([defaultPlugin, selectedPlugin]);
        await _settingService.SetSettingAsync(AppSettingService.DefaultAiPluginKey, "Codex CLI", TestContext.Current.CancellationToken);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.PluginSelectedCommand.Execute(sut.DevelopmentAutomationPlugins.Single(entry => entry.Plugin == selectedPlugin));

        SettingsView.ResolveCliPluginForHelp(sut).Should().BeSameAs(selectedPlugin);
    }

    /// <summary>SpeichernAsync zeigt Fehlermeldung wenn Pflichtfeld leer ist und speichert nicht.</summary>
    [Fact]
    public async Task SaveAsync_ValidationFailed_ShowsErrorMessage()
    {
        var field = new PluginSettingField("token", "Token", PluginSettingFieldType.Secret, IsRequired: true);
        var group = new PluginSettingGroup("Auth", [field]);
        var scmPlugin = CreateScmPluginMock("GitHub", [group]).Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([scmPlugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.ScmPluginSelectedCommand.Execute(scmPlugin);

        sut.SelectedPluginSettings[0].Entries[0].Value = string.Empty;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().NotBeNullOrEmpty();
        sut.SuccessMessage.Should().BeNull();
        var savedValue = _pluginSettingsService.GetValue(scmPlugin, field);
        savedValue.Should().BeNull();
    }

    /// <summary>SpeichernAsync konvertiert Boolean-Werte korrekt zu "true"/"false" Strings.</summary>
    [Fact]
    public async Task SaveAsync_BooleanField_ConvertsCorrect()
    {
        var field = new PluginSettingField("debug", "Debug", PluginSettingFieldType.Boolean);
        var group = new PluginSettingGroup("Entwicklung", [field]);
        var scmPlugin = CreateScmPluginMock("GitHub", [group]).Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([scmPlugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.ScmPluginSelectedCommand.Execute(scmPlugin);

        sut.SelectedPluginSettings[0].Entries[0].BoolValue = true;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        var savedValue = _pluginSettingsService.GetValue(scmPlugin, field);
        savedValue.Should().Be("true");
    }

    /// <summary>LadenAsync lädt Promptvorlagen in die editierbare Collection.</summary>
    [Fact]
    public async Task LoadAsync_LoadsPromptTemplates()
    {
        await _promptTemplatesService.CreateAsync("Vorlage", "Text", TestContext.Current.CancellationToken);
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.PromptTemplates.Should().ContainSingle();
        sut.PromptTemplates[0].Name.Should().Be("Vorlage");
        sut.PromptTemplates[0].PromptText.Should().Be("Text");
    }

    /// <summary>SpeichernAsync persistiert neue und geänderte Promptvorlagen.</summary>
    [Fact]
    public async Task SaveAsync_SavesPromptTemplates()
    {
        await _promptTemplatesService.CreateAsync("Alt", "Alter Text", TestContext.Current.CancellationToken);
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.PromptTemplates[0].Name = "Neu";
        sut.PromptTemplates[0].PromptText = "Neuer Text";
        sut.AddPromptTemplateCommand.Execute(null);
        sut.PromptTemplates[1].Name = "Zweite";
        sut.PromptTemplates[1].PromptText = "Zweiter Text";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        var templates = await _promptTemplatesService.GetAllAsync(TestContext.Current.CancellationToken);
        templates.Should().HaveCount(2);
        templates.Should().Contain(v => v.Name == "Neu" && v.PromptText == "Neuer Text");
        templates.Should().Contain(v => v.Name == "Zweite" && v.PromptText == "Zweiter Text");
    }

    /// <summary>SpeichernAsync validiert leere Promptvorlagenfelder.</summary>
    [Fact]
    public async Task SaveAsync_ValidatesEmptyPrompttext()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.AddPromptTemplateCommand.Execute(null);
        sut.PromptTemplates[0].Name = "Vorlage";
        sut.PromptTemplates[0].PromptText = string.Empty;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("Prompttext");
        (await _promptTemplatesService.GetAllAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    /// <summary>LadenAsync befüllt die Aktivierungs-Collections mit dem aktuellen Status je Plugin.</summary>
    [Fact]
    public async Task Load_PopulatesActivationCollections_WithStatus()
    {
        var scmPlugin = CreateScmPluginMock("GitHub").Object;
        var aiPlugin = CreateAiPluginMock("Claude").Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([scmPlugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([aiPlugin]);
        await _pluginActivationService.SetPluginEnabledAsync("github", false, TestContext.Current.CancellationToken);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SourceCodeManagementPlugins.Should().ContainSingle();
        sut.SourceCodeManagementPlugins[0].PluginPrefix.Should().Be("github");
        sut.SourceCodeManagementPlugins[0].IsEnabled.Should().BeFalse();
        sut.DevelopmentAutomationPlugins.Should().ContainSingle();
        sut.DevelopmentAutomationPlugins[0].PluginPrefix.Should().Be("claude");
        sut.DevelopmentAutomationPlugins[0].IsEnabled.Should().BeTrue();
    }

    /// <summary>Umschalten eines Aktivierungsstatus und Speichern persistiert den Status über PluginActivationService.</summary>
    [Fact]
    public async Task TogglePlugin_SaveAnd_PersistedStatus()
    {
        var scmPlugin1 = CreateScmPluginMock("GitHub").Object;
        var scmPlugin2 = CreateScmPluginMock("GitLab").Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([scmPlugin1, scmPlugin2]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SourceCodeManagementPlugins.Single(p => p.PluginPrefix == "gitlab").IsEnabled = false;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        var savedStatus = await _pluginActivationService.IsPluginEnabledAsync("gitlab", TestContext.Current.CancellationToken);
        savedStatus.Should().BeFalse();
    }

    /// <summary>SpeichernAsync verhindert das Deaktivieren des letzten aktiven Plugins einer Kategorie.</summary>
    [Fact]
    public async Task Save_PreventsDeactivateOfLastPlugins()
    {
        var scmPlugin = CreateScmPluginMock("GitHub").Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([scmPlugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SourceCodeManagementPlugins[0].IsEnabled = false;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("Mindestens ein");
        var savedStatus = await _pluginActivationService.IsPluginEnabledAsync("github", TestContext.Current.CancellationToken);
        savedStatus.Should().BeTrue();
    }

    /// <summary>LoadCommand fällt bei fehlenden oder unbekannten gespeicherten Update-Werten auf die Defaults zurück.</summary>
    [Fact]
    public async Task UpdateSettings_DefaultsAndInvalidValues()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();

        // Fehlende Werte -> Defaults (Nur prüfen / Produktivversionen)
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedUpdateMode.Should().Be(UpdateModeOption.ForMode(UpdateMode.CheckOnly));
        sut.SelectedUpdatePath.Should().Be(UpdatePathOption.ForPath(UpdatePathChannelResolver.StableVersionsPath));
        sut.DerivedUpdateChannel.Should().Be(UpdatePathText.ChannelStable);

        // Unbekannte gespeicherte Werte -> Defaults
        await _settingService.SetSettingAsync(AppSettingService.UpdateModeKey, "unbekannt", TestContext.Current.CancellationToken);
        await _settingService.SetSettingAsync(AppSettingService.UpdatePathKey, "kein-pfad", TestContext.Current.CancellationToken);
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedUpdateMode.Should().Be(UpdateModeOption.ForMode(UpdateMode.CheckOnly));
        sut.SelectedUpdatePath.Should().Be(UpdatePathOption.ForPath(UpdatePathChannelResolver.StableVersionsPath));

        // Eine fehlende Auswahl (kein Eintrag aus UpdateModusOptionen) wird nicht gespeichert.
        UpdateSettings? published = null;
        sut.UpdateSettingsSaved += (_, s) => published = s;
        sut.SelectedUpdateMode = null;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        published.Should().BeNull("eine fehlende Modus-Auswahl darf nicht gespeichert werden");
        sut.ErrorMessage.Should().NotBeNullOrEmpty();

        // Auch eine fehlende Pfad-Auswahl wird nicht gespeichert.
        sut.SelectedUpdateMode = UpdateModeOption.ForMode(UpdateMode.CheckOnly);
        sut.SelectedUpdatePath = null;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        published.Should().BeNull("eine fehlende Pfad-Auswahl darf nicht gespeichert werden");
        sut.ErrorMessage.Should().NotBeNullOrEmpty();
        (await _settingService.GetUpdateSettingsAsync(TestContext.Current.CancellationToken))
            .Should().Be(new UpdateSettings(UpdateMode.CheckOnly, UpdatePathChannelResolver.StableVersionsPath));
    }

    /// <summary>Alle drei Update-Modi in Kombination mit beiden Update-Pfaden werden gespeichert und nach erneutem Laden wiederhergestellt.</summary>
    [Theory]
    [InlineData(UpdateMode.Off, UpdatePathChannelResolver.StableVersionsPath)]
    [InlineData(UpdateMode.Off, UpdatePathChannelResolver.PrereleaseVersionsPath)]
    [InlineData(UpdateMode.CheckOnly, UpdatePathChannelResolver.StableVersionsPath)]
    [InlineData(UpdateMode.CheckOnly, UpdatePathChannelResolver.PrereleaseVersionsPath)]
    [InlineData(UpdateMode.CheckAndRunAtStartup, UpdatePathChannelResolver.StableVersionsPath)]
    [InlineData(UpdateMode.CheckAndRunAtStartup, UpdatePathChannelResolver.PrereleaseVersionsPath)]
    public async Task UpdateSettings_SaveLoadAllValues(UpdateMode mode, string updatePath)
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        UpdateSettings? published = null;
        sut.UpdateSettingsSaved += (_, s) => published = s;

        sut.SelectedUpdateMode = UpdateModeOption.ForMode(mode);
        sut.SelectedUpdatePath = UpdatePathOption.ForPath(updatePath);
        var expectedChannel = updatePath == UpdatePathChannelResolver.PrereleaseVersionsPath
            ? UpdatePathText.ChannelReleaseCandidate
            : UpdatePathText.ChannelStable;
        sut.DerivedUpdateChannel.Should().Be(expectedChannel);
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        published.Should().Be(new UpdateSettings(mode, updatePath),
            "das Event muss den tatsächlich gespeicherten Snapshot liefern");

        var saved = await _settingService.GetUpdateSettingsAsync(TestContext.Current.CancellationToken);
        saved.Should().Be(new UpdateSettings(mode, updatePath));

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedUpdatePath.Should().Be(UpdatePathOption.ForPath(updatePath));
        sut.SelectedUpdateMode.Should().Be(UpdateModeOption.ForMode(mode));
    }

    /// <summary>Das UpdateSettingsSaved-Event wird direkt nach dem Update-Speichern ausgelöst – auch wenn ein späterer Speicherschritt fehlschlägt.</summary>
    [Fact]
    public async Task UpdateSettings_EventFiresBeforeLaterSettingsFailure()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        var eventCount = 0;
        UpdateSettings? published = null;
        sut.UpdateSettingsSaved += (_, s) =>
        {
            eventCount++;
            published = s;
        };

        sut.SelectedUpdateMode = UpdateModeOption.ForMode(UpdateMode.Off);
        // Relativer Pfad -> der spätere Arbeitsverzeichnis-Speicherschritt schlägt fehl.
        sut.WorkingDirectory = "relativer-pfad-ohne-root";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        eventCount.Should().Be(1, "das Event muss trotz des späteren Fehlers ausgelöst worden sein");
        published.Should().Be(new UpdateSettings(UpdateMode.Off, UpdatePathChannelResolver.StableVersionsPath));
        sut.ErrorMessage.Should().NotBeNullOrEmpty();
        (await _settingService.GetUpdateSettingsAsync(TestContext.Current.CancellationToken))
            .Should().Be(new UpdateSettings(UpdateMode.Off, UpdatePathChannelResolver.StableVersionsPath),
                "die Update--Einstellungen müssen trotz späterem Fehler persistiert sein");
    }

    /// <summary>VerwerfenAsync lädt neu, ohne das UpdateSettingsSaved-Event auszulösen oder Werte zu schreiben.</summary>
    [Fact]
    public async Task UpdateSettings_DiscardDoesNotPublish()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        var eventCount = 0;
        sut.UpdateSettingsSaved += (_, _) => eventCount++;

        // Ungespeicherte Änderungen -> Verwerfen lädt neu, ohne zu publizieren
        sut.SelectedUpdateMode = UpdateModeOption.ForMode(UpdateMode.Off);
        sut.SelectedUpdatePath = UpdatePathOption.ForPath(UpdatePathChannelResolver.PrereleaseVersionsPath);
        await ((AsyncRelayCommand)sut.DiscardCommand).ExecuteAsync();

        eventCount.Should().Be(0, "Verwerfen darf kein UpdateSettingsSaved-Ereignis auslösen");
        sut.SelectedUpdateMode.Should().Be(UpdateModeOption.ForMode(UpdateMode.CheckOnly));
        sut.SelectedUpdatePath.Should().Be(UpdatePathOption.ForPath(UpdatePathChannelResolver.StableVersionsPath));
        (await _settingService.GetUpdateSettingsAsync(TestContext.Current.CancellationToken))
            .Should().Be(new UpdateSettings(UpdateMode.CheckOnly, UpdatePathChannelResolver.StableVersionsPath),
                "Verwerfen darf keine Update-Werte schreiben");
    }

    /// <summary>LoadCommand füllt die SCM--Einstellungen mit den Defaults: Überwachung aktiv, Standard-Trigger.</summary>
    [Fact]
    public async Task LoadCommand_LoadsScmMonitoringDefaults()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsScmMonitoringEnabled.Should().BeTrue();
        sut.ScmTriggerKeyword.Should().Be(ScmEventValidationService.DefaultTriggerKeyword);
    }

    /// <summary>SpeichernCommand persistiert den Überwachungs-Schalter und das getrimmte Trigger-Keyword.</summary>
    [Fact]
    public async Task SaveCommand_PersistsScmMonitoringSettings()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsScmMonitoringEnabled = false;
        sut.ScmTriggerKeyword = "  !Bearbeite  ";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetBoolSettingAsync(AppSettingService.ScmMonitoringEnabledKey, TestContext.Current.CancellationToken))
            .Should().BeFalse();
        (await _settingService.GetSettingAsync(AppSettingService.ScmTriggerKeywordKey, TestContext.Current.CancellationToken))
            .Should().Be("!Bearbeite");

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.IsScmMonitoringEnabled.Should().BeFalse();
        sut.ScmTriggerKeyword.Should().Be("!Bearbeite");
    }

    /// <summary>Ein leeres Trigger-Keyword wird abgelehnt und nicht gespeichert.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SaveCommand_RejectsEmptyScmTriggerKeyword(string keyword)
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.ScmTriggerKeyword = keyword;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("Trigger-Keyword");
        sut.SuccessMessage.Should().BeNull();
        (await _settingService.GetSettingAsync(AppSettingService.ScmTriggerKeywordKey, TestContext.Current.CancellationToken))
            .Should().BeNull("ein ungültiges Keyword darf nicht persistiert werden");
    }

    /// <summary>Ein leeres Trigger-Keyword blockiert das Speichern nicht, solange das Feld nicht
    /// wirksam ist — bei deaktivierter Ereignisüberwachung ist der Bereich ausgeblendet.</summary>
    [Fact]
    public async Task SaveCommand_EmptyTriggerKeyword_MonitoringDisabled_Saves()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsScmMonitoringEnabled = false;
        sut.ScmTriggerKeyword = "   ";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        sut.SuccessMessage.Should().NotBeNull();
    }

    /// <summary>Im SeparatesKonto-Modus ist das Trigger-Keyword-Feld ausgeblendet; ein leerer
    /// Wert blockiert das Speichern daher nicht.</summary>
    [Fact]
    public async Task SaveCommand_EmptyTriggerKeyword_SeparatesAccount_Saves()
    {
        var plugin = CreateGitHubPluginMock().Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([plugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        _credentialStore.SetCredential("Softwareschmiede.GitHub.AgentToken", "bot-token");
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedAccountMode = ScmAccountModeOption.ForMode(ScmAccountMode.SeparateAccount);
        sut.ScmTriggerKeyword = "   ";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetScmAccountModeAsync(TestContext.Current.CancellationToken)).Should().Be(ScmAccountMode.SeparateAccount);
    }

    /// <summary>Eine ungültige Wartezeit blockiert das Speichern nicht, solange die
    /// Abschlussüberwachung deaktiviert ist — das Feld ist dann deaktiviert und nicht wirksam;
    /// der gespeicherte Wert bleibt unberührt.</summary>
    [Fact]
    public async Task SaveCommand_InvalidWait_TaskCompletionDisabled_Saves()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsScmTaskCompletionEnabled = false;
        sut.ScmTaskCompletionWaitMinutes = "keine Zahl";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        sut.SuccessMessage.Should().NotBeNull();
        (await _settingService.GetScmTaskCompletionWaitMinutesAsync(TestContext.Current.CancellationToken))
            .Should().Be(AppSettingService.ScmTaskCompletionDefaultWaitMinutes,
                "die nicht wirksame Wartezeit darf nicht überschrieben werden");
    }

    /// <summary>„Verwerfen“ stellt die gespeicherten Auswahlen wieder her und benachrichtigt dabei
    /// auch die abgeleiteten Anzeige-Properties (Sichtbarkeit, Enabled-Zustand, Panel-Status) —
    /// die UI bleibt nach dem Wiederherstellen konsistent.</summary>
    [Fact]
    public async Task DiscardCommand_NotifiesDependentDisplayProperties()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        // Probehalber vom gespeicherten Standard abweichende Werte setzen.
        sut.SelectedBackmergeMode = ScmBackmergeModeOption.ForMode(ScmBackmergeMode.Global);
        sut.SelectedAccountMode = ScmAccountModeOption.ForMode(ScmAccountMode.SeparateAccount);
        sut.IsScmMonitoringEnabled = false;
        sut.IsScmTaskCompletionEnabled = false;

        var changes = new List<string?>();
        sut.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        await ((AsyncRelayCommand)sut.DiscardCommand).ExecuteAsync();

        sut.SelectedBackmergeMode?.Mode.Should().Be(ScmBackmergeMode.Disabled);
        sut.SelectedAccountMode?.Mode.Should().Be(ScmAccountMode.UserAccount);
        sut.IsProcessRunsFieldEnabled.Should().BeFalse();
        sut.ProcessRunsStatusText.Should().Be("deaktiviert");
        sut.IsTriggerKeywordVisible.Should().BeTrue();
        changes.Should().Contain(nameof(sut.IsProcessRunsFieldEnabled));
        changes.Should().Contain(nameof(sut.ProcessRunsStatusText));
        changes.Should().Contain(nameof(sut.IsTriggerKeywordVisible));
        changes.Should().Contain(nameof(sut.IsPromptAppendVisible));
        changes.Should().Contain(nameof(sut.IsMonitoringModeEnabled));
        changes.Should().Contain(nameof(sut.WorkItemsExecuteStatusText));
        changes.Should().Contain(nameof(sut.IsTaskCompletionFieldEnabled));
        changes.Should().Contain(nameof(sut.WorkItemsExitStatusText));
    }

    /// <summary>LoadCommand lädt den Backmerge-Modus; ohne gespeicherten Eintrag gilt „Deaktiviert“.</summary>
    [Fact]
    public async Task LoadCommand_LoadsBackmergeModeDefaults()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedBackmergeMode.Should().Be(ScmBackmergeModeOption.ForMode(ScmBackmergeMode.Disabled));
        sut.BackmergeModeOptions.Should().HaveCount(3);
    }

    /// <summary>SpeichernCommand persistiert den gewählten Backmerge-Modus und lädt ihn beim Neuladen zurück.</summary>
    [Fact]
    public async Task SaveCommand_PersistsBackmergeMode()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedBackmergeMode = ScmBackmergeModeOption.ForMode(ScmBackmergeMode.ProjectScoped);
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetScmBackmergeModeAsync(TestContext.Current.CancellationToken)).Should().Be(ScmBackmergeMode.ProjectScoped);

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedBackmergeMode.Should().Be(ScmBackmergeModeOption.ForMode(ScmBackmergeMode.ProjectScoped));
    }

    /// <summary>LoadCommand füllt die fünf SCM-Prompt-Anhänge mit leeren Feldern, wenn nichts gespeichert ist.</summary>
    [Fact]
    public async Task LoadCommand_LoadsScmPromptAppendixDefaults()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.ScmPromptAppendixGeneral.Should().BeEmpty();
        sut.ScmPromptAppendixIssue.Should().BeEmpty();
        sut.ScmPromptAppendixIssueComment.Should().BeEmpty();
        sut.ScmPromptAppendixPullRequest.Should().BeEmpty();
        sut.ScmPromptAppendixPullRequestComment.Should().BeEmpty();
    }

    /// <summary>SpeichernCommand persistiert alle fünf SCM-Prompt-Anhänge (mehrzeilig möglich) und
    /// lädt sie nach einem Neuladen unverändert zurück.</summary>
    [Fact]
    public async Task SaveCommand_PersistsAndReloadsScmPromptAppendices()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.ScmPromptAppendixGeneral = "Immer auf Deutsch antworten.";
        sut.ScmPromptAppendixIssue = "Issue:\nReproduktion prüfen.";
        sut.ScmPromptAppendixIssueComment = "Issue-Kommentar-Anhang";
        sut.ScmPromptAppendixPullRequest = "PR-Anhang";
        sut.ScmPromptAppendixPullRequestComment = "PR-Kommentar-Anhang";
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetSettingAsync(AppSettingService.ScmPromptAppendGeneralKey, TestContext.Current.CancellationToken))
            .Should().Be("Immer auf Deutsch antworten.");
        (await _settingService.GetSettingAsync(AppSettingService.ScmPromptAppendIssueKey, TestContext.Current.CancellationToken))
            .Should().Be("Issue:\nReproduktion prüfen.");
        (await _settingService.GetSettingAsync(AppSettingService.ScmPromptAppendIssueCommentKey, TestContext.Current.CancellationToken))
            .Should().Be("Issue-Kommentar-Anhang");
        (await _settingService.GetSettingAsync(AppSettingService.ScmPromptAppendPullRequestKey, TestContext.Current.CancellationToken))
            .Should().Be("PR-Anhang");
        (await _settingService.GetSettingAsync(AppSettingService.ScmPromptAppendPullRequestCommentKey, TestContext.Current.CancellationToken))
            .Should().Be("PR-Kommentar-Anhang");

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.ScmPromptAppendixGeneral.Should().Be("Immer auf Deutsch antworten.");
        sut.ScmPromptAppendixIssue.Should().Be("Issue:\nReproduktion prüfen.");
        sut.ScmPromptAppendixIssueComment.Should().Be("Issue-Kommentar-Anhang");
        sut.ScmPromptAppendixPullRequest.Should().Be("PR-Anhang");
        sut.ScmPromptAppendixPullRequestComment.Should().Be("PR-Kommentar-Anhang");
    }

    /// <summary>Leere oder nur aus Leerraum bestehende Anhänge werden nicht gespeichert (leer = nichts anhängen);
    /// ein geleertes Feld entfernt den wirksamen Wert wieder.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SaveCommand_BlankScmPromptAppendix_StoresNoValue(string blank)
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        await _settingService.SetSettingAsync(AppSettingService.ScmPromptAppendIssueKey, "vorhanden", TestContext.Current.CancellationToken);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.ScmPromptAppendixIssue.Should().Be("vorhanden");

        sut.ScmPromptAppendixIssue = blank;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        sut.SuccessMessage.Should().NotBeNull();
        (await _settingService.GetSettingAsync(AppSettingService.ScmPromptAppendIssueKey, TestContext.Current.CancellationToken))
            .Should().BeNull("ein leerer Anhang hängt nichts an und wird als leerer Wert persistiert");
    }

    private static Mock<IGitPlugin> CreateGitHubPluginMock()
    {
        var mock = new Mock<IGitPlugin>();
        mock.Setup(p => p.PluginName).Returns("GitHub");
        mock.Setup(p => p.PluginPrefix).Returns("Softwareschmiede.GitHub");
        mock.Setup(p => p.PluginType).Returns(PluginType.SourceCodeManagement);
        mock.Setup(p => p.GetSettingGroups()).Returns(
        [
            new PluginSettingGroup("Authentifizierung",
            [
                new PluginSettingField("Token", "Personal Access Token", PluginSettingFieldType.Secret, IsRequired: true),
                new PluginSettingField("AgentToken", "Personal Access Token des separaten Kontos", PluginSettingFieldType.Secret)
            ])
        ]);
        return mock;
    }

    /// <summary>LoadCommand lädt den Konto-Modus; ohne Eintrag gilt „Benutzerkonto“.</summary>
    [Fact]
    public async Task LoadCommand_LoadsAccountModeDefaults()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedAccountMode.Should().Be(ScmAccountModeOption.ForMode(ScmAccountMode.UserAccount));
        sut.AccountModeOptions.Should().HaveCount(2);
    }

    /// <summary>SpeichernCommand persistiert den gewählten Konto-Modus und lädt ihn beim Neuladen zurück.</summary>
    [Fact]
    public async Task SaveCommand_PersistsAccountMode()
    {
        var plugin = CreateGitHubPluginMock().Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([plugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        _credentialStore.SetCredential("Softwareschmiede.GitHub.AgentToken", "bot-token");
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedAccountMode = ScmAccountModeOption.ForMode(ScmAccountMode.SeparateAccount);
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetScmAccountModeAsync(TestContext.Current.CancellationToken)).Should().Be(ScmAccountMode.SeparateAccount);

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedAccountMode.Should().Be(ScmAccountModeOption.ForMode(ScmAccountMode.SeparateAccount));
    }

    /// <summary>Eine fehlende Konto-Modus-Auswahl wird nicht gespeichert.</summary>
    [Fact]
    public async Task SaveCommand_RejectsMissingAccountMode()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedAccountMode = null;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().NotBeNullOrEmpty();
        (await _settingService.GetScmAccountModeAsync(TestContext.Current.CancellationToken)).Should().Be(ScmAccountMode.UserAccount);
    }

    /// <summary>SeparatesKonto ohne AgentToken wird abgelehnt — der Modus bleibt unpersistiert.</summary>
    [Fact]
    public async Task SaveCommand_SeparatesAccountWithoutAgentToken_ShowsErrorMessage()
    {
        var plugin = CreateGitHubPluginMock().Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([plugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedAccountMode = ScmAccountModeOption.ForMode(ScmAccountMode.SeparateAccount);
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("separaten Kontos").And.Contain("Authentifizierung");
        sut.SuccessMessage.Should().BeNull();
        (await _settingService.GetScmAccountModeAsync(TestContext.Current.CancellationToken)).Should().Be(ScmAccountMode.UserAccount);
    }

    /// <summary>Ein gerade im Formular eingetragener AgentToken-Wert zählt bereits bei der Pflichtprüfung —
    /// Token eintragen und Modus wählen gelingt in einem Speicherschritt.</summary>
    [Fact]
    public async Task SaveCommand_SeparatesAccount_FormValueSatisfiesAgentTokenRequirement()
    {
        var plugin = CreateGitHubPluginMock().Object;
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([plugin]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.ScmPluginSelectedCommand.Execute(plugin);
        sut.SelectedPluginSettings.SelectMany(g => g.Entries).Single(e => e.Field.Key == "Token").Value = "user-token";
        sut.SelectedPluginSettings.SelectMany(g => g.Entries).Single(e => e.Field.Key == "AgentToken").Value = "bot-token";

        sut.SelectedAccountMode = ScmAccountModeOption.ForMode(ScmAccountMode.SeparateAccount);
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetScmAccountModeAsync(TestContext.Current.CancellationToken)).Should().Be(ScmAccountMode.SeparateAccount);
        _credentialStore.GetCredential("Softwareschmiede.GitHub.AgentToken").Should().Be("bot-token");
    }

    /// <summary>LoadCommand lädt den Prüfmodus der Abschlussüberwachung; ohne Eintrag gilt „Ereignisgesteuert“.</summary>
    [Fact]
    public async Task LoadCommand_LoadsCheckmodeDefaults()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedScmTaskCompletionCheckmode.Should().Be(ScmTaskCompletionCheckModeOption.ForMode(ScmTaskCompletionCheckMode.EventDriven));
        sut.ScmTaskCompletionCheckmodeOptions.Should().HaveCount(2);
    }

    /// <summary>SpeichernCommand persistiert den Prüfmodus und lädt ihn beim Neuladen zurück.</summary>
    [Fact]
    public async Task SaveCommand_PersistsCheckmode()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedScmTaskCompletionCheckmode = ScmTaskCompletionCheckModeOption.ForMode(ScmTaskCompletionCheckMode.AllWorkItems);
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetScmTaskCompletionCheckModeAsync(TestContext.Current.CancellationToken)).Should().Be(ScmTaskCompletionCheckMode.AllWorkItems);

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedScmTaskCompletionCheckmode.Should().Be(ScmTaskCompletionCheckModeOption.ForMode(ScmTaskCompletionCheckMode.AllWorkItems));
    }

    /// <summary>Eine fehlende Prüfmodus-Auswahl wird nicht gespeichert.</summary>
    [Fact]
    public async Task SaveCommand_RejectsMissingCheckmode()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedScmTaskCompletionCheckmode = null;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().NotBeNullOrEmpty();
        (await _settingService.GetScmTaskCompletionCheckModeAsync(TestContext.Current.CancellationToken)).Should().Be(ScmTaskCompletionCheckMode.EventDriven);
    }

    /// <summary>LoadCommand lädt die Backmerge-Optionen; ohne Eintrag sind beide deaktiviert.</summary>
    [Fact]
    public async Task LoadCommand_LoadsBackmergeOptionsDefaults()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsScmBackmergeDraftActivation.Should().BeFalse();
        sut.IsScmBackmergeAdminMerge.Should().BeFalse();
    }

    /// <summary>SpeichernCommand persistiert beide Backmerge-Optionen unabhängig voneinander und lädt sie zurück.</summary>
    [Fact]
    public async Task SaveCommand_PersistsBackmergeOptions()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsScmBackmergeDraftActivation = true;
        sut.IsScmBackmergeAdminMerge = true;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetScmBackmergeDraftActivationAsync(TestContext.Current.CancellationToken)).Should().BeTrue();
        (await _settingService.GetScmBackmergeAdminMergeAsync(TestContext.Current.CancellationToken)).Should().BeTrue();

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.IsScmBackmergeDraftActivation.Should().BeTrue();
        sut.IsScmBackmergeAdminMerge.Should().BeTrue();
    }

    /// <summary>Der Überwachungsmodus ist nur bedienbar, Trigger-Keyword und Prompt-Anhänge nur sichtbar,
    /// solange die Ereignisüberwachung aktiviert ist.</summary>
    [Fact]
    public async Task ExecuteWorkItems_DerivationsSequenceTheToggle()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsMonitoringModeEnabled.Should().BeTrue();
        sut.IsTriggerKeywordVisible.Should().BeTrue("Benutzerkonto ist der Standard-Modus");
        sut.IsPromptAppendVisible.Should().BeTrue();
        sut.WorkItemsExecuteStatusText.Should().Be("aktiviert");

        sut.SelectedAccountMode = ScmAccountModeOption.ForMode(ScmAccountMode.SeparateAccount);
        sut.IsTriggerKeywordVisible.Should().BeFalse("im SeparatesKonto gilt die Erwähnung statt des Keywords");
        sut.IsPromptAppendVisible.Should().BeTrue();

        sut.IsScmMonitoringEnabled = false;
        sut.IsMonitoringModeEnabled.Should().BeFalse();
        sut.IsTriggerKeywordVisible.Should().BeFalse();
        sut.IsPromptAppendVisible.Should().BeFalse();
        sut.WorkItemsExecuteStatusText.Should().Be("deaktiviert");
    }

    /// <summary>Prüfmodus und Wartezeit folgen dem Abschlussüberwachungs-Schalter; der Status zeigt den Schaltzustand.</summary>
    [Fact]
    public async Task EndWorkItems_DerivationsSequenceTheToggle()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsTaskCompletionFieldEnabled.Should().BeTrue();
        sut.WorkItemsExitStatusText.Should().Be("aktiviert");

        sut.IsScmTaskCompletionEnabled = false;
        sut.IsTaskCompletionFieldEnabled.Should().BeFalse();
        sut.WorkItemsExitStatusText.Should().Be("deaktiviert");
    }

    /// <summary>Die Backmerge-Optionen sind nur bedienbar, solange der Backmerge-Modus nicht „Deaktiviert“ ist.</summary>
    [Fact]
    public async Task Processflows_DerivationsSequenceTheBackmergeMode()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsProcessRunsFieldEnabled.Should().BeFalse("Standard ist Deaktiviert");
        sut.ProcessRunsStatusText.Should().Be("deaktiviert");

        sut.SelectedBackmergeMode = ScmBackmergeModeOption.ForMode(ScmBackmergeMode.Global);
        sut.IsProcessRunsFieldEnabled.Should().BeTrue();
        sut.ProcessRunsStatusText.Should().Be("aktiviert");

        sut.SelectedBackmergeMode = ScmBackmergeModeOption.ForMode(ScmBackmergeMode.ProjectScoped);
        sut.IsProcessRunsFieldEnabled.Should().BeTrue();
        sut.ProcessRunsStatusText.Should().Be("aktiviert");
    }

    /// <summary>Altbestand ohne expliziten Modus startet klassisch: klassische Dimensionen sind
    /// sichtbar, smarte Optionen nicht; die zertifizierte Pluginliste enthält nur Copilot.</summary>
    [Fact]
    public async Task ProcessingMode_DefaultLoad_IsClassicAndShowsOnlyCertifiedPlugin()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.GetCertifiedPlugins()).Returns([
            new OrchestrationPluginOption(AppSettingService.DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125")]);
        var sut = CreateSut(orchestrationPluginCertificationService: certification.Object);

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedProcessingMode.Should().Be(ScmProcessingModeOption.Classic);
        sut.IsClassicMonitoringSelected.Should().BeTrue();
        sut.IsSmartOrchestrationSelected.Should().BeFalse();
        sut.IsTriggerKeywordVisible.Should().BeTrue();
        sut.IsPromptAppendVisible.Should().BeTrue();
        sut.IsClassicExecutionOptionsVisible.Should().BeTrue();
        sut.WorkItemsExecuteStatusText.Should().Be("aktiviert");
        sut.OrchestrationPluginOptions.Should().ContainSingle(x => x.PluginId == AppSettingService.DefaultOrchestrationPluginId);
        sut.OrchestrationPluginOptions.Should().NotContain(x => x.Label.StartsWith("Nicht zertifiziert", StringComparison.Ordinal));
        var expectedMaximum = string.Format(CultureInfo.CurrentCulture, "{0:N0}", 65536);
        sut.GlobalOrchestrationPromptByteCountText.Should().Contain(expectedMaximum,
            "die Anzeige formatiert die Byte-Obergrenze in der jeweiligen Laufzeitkultur");
        sut.IsOrchestrationCompletionVisible.Should().BeFalse();
    }

    /// <summary>Die Auswahl smart ändert sofort nur die Sichtbarkeit; erst Speichern darf persistieren.</summary>
    [Fact]
    public async Task ProcessingMode_SelectingSmart_ChangesVisibilityWithoutPersisting()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var sut = CreateSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.SelectedProcessingMode = ScmProcessingModeOption.Smart;

        sut.IsSmartOrchestrationSelected.Should().BeTrue();
        sut.IsClassicMonitoringSelected.Should().BeFalse();
        sut.IsTriggerKeywordVisible.Should().BeFalse();
        sut.IsDelayKeywordVisible.Should().BeFalse();
        sut.IsPromptAppendVisible.Should().BeFalse();
        sut.IsClassicExecutionOptionsVisible.Should().BeFalse();
        sut.WorkItemsExecuteStatusText.Should().Be("aktiviert", "die ungespeicherte Auswahl darf den wirksamen Funktionsstatus nicht als smart darstellen");
        sut.SmartOrchestrationGateText.Should().Contain("Voraussetzungen");
        (await _settingService.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring, "die Auswahl allein darf noch nichts speichern");
    }

    /// <summary>Bei verweigerter smarter Aktivierung bleibt der wirksame Modus klassisch, die
    /// Gründe werden im smarten Gate-Text sichtbar und andere Einstellungen werden nicht halb
    /// gespeichert. Steht die Verweigerung durch die billigen Vorprüfungen bereits fest, wird die
    /// teure Kompatibilitätsprobe fail-closed übersprungen — ihr Grund und ihre Prüfpunkt-Diagnose
    /// erscheinen erst, wenn die Vorprüfungen passieren und die Probe tatsächlich läuft.</summary>
    [Fact]
    public async Task SaveAsync_SmartActivationDenied_KeepsClassicModeAndShowsAllReasons()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(GitHubAppAdminErrorKind.ServerUnavailable, "Status-Server nicht erreichbar"));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Error(GitHubAppAdminErrorKind.ServerUnavailable, "Diagnose nicht erreichbar"));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.GetCertifiedPlugins()).Returns([
            new OrchestrationPluginOption(AppSettingService.DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125")]);
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Copilot-Version ist nicht zertifiziert", CheckId: "executable-certification-failed"));
        var modeService = new ScmProcessingModeService(
            _db,
            _settingService,
            admin.Object,
            certification.Object,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());
        var promptService = new OrchestrationPromptService(_db, NullLogger<OrchestrationPromptService>.Instance);
        var sut = CreateSut(modeService, promptService, certification.Object);
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedProcessingMode = ScmProcessingModeOption.Smart;
        sut.ScmTriggerKeyword = "#nicht-speichern";

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("Smarte Orchestrierung kann nicht aktiviert werden");
        sut.SmartOrchestrationGateText.Should().Contain("Status-Server nicht erreichbar");
        sut.SmartOrchestrationGateText.Should().Contain("Diagnose nicht erreichbar");
        sut.SmartOrchestrationGateText.Should().NotContain("Copilot-Version ist nicht zertifiziert",
            "die teure Probe wird bei bereits feststehender Verweigerung übersprungen — ihr Grund erscheint nicht");
        sut.SmartOrchestrationGateDiagnosticsText.Should().BeNull(
            "ohne Probelauf gibt es auch keine Prüfpunkt-Diagnose");
        certification.Verify(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "die Probe darf bei verweigernden billigen Vorprüfungen nicht starten");
        (await _settingService.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring, "verweigerte Aktivierung ändert den wirksamen Modus nicht");
        (await _settingService.GetSettingAsync(AppSettingService.ScmTriggerKeywordKey, TestContext.Current.CancellationToken))
            .Should().BeNull("bei Gating-Verweigerung werden andere Einstellungen nicht als halb gespeicherter Dialog übernommen");
        (await _db.OrchestrationPrompts.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        // Passieren die billigen Vorprüfungen, läuft die Probe: Ihr verständlicher Grund wird
        // sichtbar und ihre strukturierte Prüfpunkt-ID erscheint deutlich abgesetzt als
        // Support-Diagnose — niemals in der primären Anwendermeldung.
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 1, 0, true,
            [
                new GitHubAppAdminConnectionSummary(Guid.NewGuid(), "app", 12, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true),
            ])));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(new GitHubAppAdminMigrationDiagnostics(
            [
                new GitHubAppAdminConnectionMigrationDiagnostics(
                    Guid.NewGuid(), "app", 12, true, "app", null, false,
                    [new GitHubAppAdminMigrationEventTypeState("issues", true, true, true, true, [])]),
            ], [])));

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("Smarte Orchestrierung kann nicht aktiviert werden");
        sut.ErrorMessage.Should().NotContain("executable-certification-failed", "die strukturierte Prüfpunkt-ID gehört nicht in die primäre Anwendermeldung");
        sut.SmartOrchestrationGateText.Should().Contain("Copilot-Version ist nicht zertifiziert");
        sut.SmartOrchestrationGateText.Should().NotContain("executable-certification-failed");
        sut.SmartOrchestrationGateDiagnosticsText.Should().Be("Prüfpunkt der Plugin-Kompatibilitätsprobe: executable-certification-failed",
            "die strukturierte Prüfpunkt-ID ist deutlich abgesetzt als Support-Diagnose verfügbar");
        (await _settingService.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring, "auch die Probe-Verweigerung ändert den wirksamen Modus nicht");
    }

    /// <summary>Der globale Orchestrierungs-Prompt ist eine eigene persistente Entität mit harter
    /// 64-KiB-UTF-8-Grenze: Überschreitungen werden verworfen, gültige Texte nicht trunkiert.</summary>
    [Fact]
    public async Task SaveAsync_OrchestrationPrompt_EnforcesByteLimitAndPersistsSeparately()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var promptService = new OrchestrationPromptService(_db, NullLogger<OrchestrationPromptService>.Instance);
        var sut = CreateSut(orchestrationPromptService: promptService);
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.GlobalOrchestrationPrompt = new string('x', OrchestrationPromptValidator.MaximumUtf8Bytes + 1);
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("64 KiB");
        (await _db.OrchestrationPrompts.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "ein zu großer Prompt wird vollständig abgelehnt statt trunkiert");

        const string validPrompt = "Projektübergreifend steuern: Kleinste verständliche Einheiten bevorzugen.";
        sut.GlobalOrchestrationPrompt = validPrompt;
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull();
        sut.SuccessMessage.Should().Contain("wirkt erst in neu gestarteten Sessions",
            "die Erfolgsmeldung muss den Wirksamkeitszeitpunkt der Prompt-Änderung verständlich benennen");
        sut.SuccessMessage.Should().Contain("bereits laufende Sessions arbeiten mit ihrer bisherigen Anweisung weiter");
        var row = await _db.OrchestrationPrompts.SingleAsync(TestContext.Current.CancellationToken);
        row.PromptText.Should().Be(validPrompt);
        (await _db.AppSettings.AnyAsync(x => x.Value != null && x.Value.Contains(validPrompt), TestContext.Current.CancellationToken))
            .Should().BeFalse("der große Prompt gehört nicht in kleine AppSetting-Werte");

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        sut.SuccessMessage.Should().Be("Einstellungen gespeichert.",
            "ohne erneute Prompt-Änderung wird kein irreführender Wirksamkeitshinweis wiederholt");
    }

    /// <summary>Smarter Laufzeitfehler und der persistente Übergangszustand sind in den Einstellungen
    /// sichtbar; der Übergangstext benennt verständlich, was abgeschlossen wird, und dass die Anwenderin nichts tun muss.</summary>
    [Fact]
    public async Task LoadAsync_SmartRuntimeErrorAndCompletionTransition_AreVisible()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        await _settingService.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        _db.Projects.Add(new Project
        {
            Id = Guid.NewGuid(),
            Name = "Drain-Projekt",
            CreatedAt = DateTimeOffset.UtcNow,
            OrchestrationTransitionState = ProjectOrchestrationTransitionState.Completing,
        });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var runtime = new SmartOrchestrationRuntimeStatus();
        runtime.ReportError("Die smarte Orchestrierung ist aktiv, aber der Server ist nicht erreichbar. Es wird kein klassischer Pull-/Inbox-Fallback aktiviert.", DateTimeOffset.UtcNow);
        var sut = CreateSut(smartOrchestrationRuntimeStatus: runtime);

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.IsSmartOrchestrationSelected.Should().BeTrue();
        sut.WorkItemsExecuteStatusText.Should().Be("aktiviert (smart)");
        sut.SmartOrchestrationRuntimeErrorText.Should().Contain("kein klassischer Pull-/Inbox-Fallback");
        sut.OrchestrationTransitionStatusText.Should().Be("Orchestrierungs-Sessions werden kontrolliert abgeschlossen — Sie müssen nichts tun.");
        sut.IsOrchestrationCompletionVisible.Should().BeTrue();
    }
    /// <summary>Der zweielementige Katalog zeigt Copilot versionsfest mit Versionslabel und Devin
    /// kompatibilitätsbasiert ohne Versionslabel; beide Optionen sind stabil identifizierbar.</summary>
    [Fact]
    public async Task Load_TwoElementCatalog_CopilotVersionPinnedDevinWithoutVersionLabel()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.GetCertifiedPlugins()).Returns([
            new OrchestrationPluginOption(AppSettingService.DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125", IsVersionPinned: true),
            new OrchestrationPluginOption("devin-acp", OrchestrationPluginDisplayNames.Devin, string.Empty, IsVersionPinned: false)]);
        var sut = CreateSut(orchestrationPluginCertificationService: certification.Object);

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.OrchestrationPluginOptions.Should().HaveCount(2);
        var copilot = sut.OrchestrationPluginOptions.Single(x => x.PluginId == AppSettingService.DefaultOrchestrationPluginId);
        copilot.Label.Should().Be("GitHub Copilot CLI (1.0.125)", "versionsfeste Plugins tragen ihre zertifizierte Version im Label");
        var devin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == "devin-acp");
        devin.Label.Should().Be(OrchestrationPluginDisplayNames.Devin);
        devin.Label.Should().NotContain("(", "kompatibilitätsbasierte Plugins tragen bewusst kein Versionslabel");
    }

    /// <summary>Die pluginabhängigen Erklär- und Hinweistexte unterscheiden Copilot (versionsfest)
    /// und Devin (kompatibilitätsbasiert, Modus smart, Inventarisierung, Probe-Modellturn) verständlich.</summary>
    [Fact]
    public async Task SelectingPlugin_SwitchesPluginDependentExplanationAndHints()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.GetCertifiedPlugins()).Returns([
            new OrchestrationPluginOption(AppSettingService.DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125", IsVersionPinned: true),
            new OrchestrationPluginOption("devin-acp", OrchestrationPluginDisplayNames.Devin, string.Empty, IsVersionPinned: false)]);
        var sut = CreateSut(orchestrationPluginCertificationService: certification.Object);
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedProcessingMode = ScmProcessingModeOption.Smart;

        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == "devin-acp");

        sut.OrchestrationPluginExplanationText.Should().Contain("Aktivierungsprobe");
        sut.OrchestrationPluginExplanationText.Should().Contain("Zugriff auf lokale Dateien, Programme und die Suche ist gesperrt");
        sut.OrchestrationPluginExplanationText.Should().Contain("ohne geheime Inhalte aufgelistet");
        sut.OrchestrationPluginExplanationText.Should().Contain("kontrollierter Probe-Durchlauf");
        sut.OrchestrationPluginExplanationText.Should().NotContain("devin-acp", "interne Plugin-IDs gehören nicht in Benutzertexte");
        sut.OrchestrationPluginExplanationText.Should().NotContain("least-privilege", "englischer Fachjargon gehört nicht in Benutzertexte");
        sut.ProcessingModeHintText.Should().Contain("Devin CLI");
        sut.SmartOrchestrationGateText.Should().Contain("Aktivierungsprobe");

        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == AppSettingService.DefaultOrchestrationPluginId);

        sut.OrchestrationPluginExplanationText.Should().Contain("zertifizierten Version");
        sut.OrchestrationPluginExplanationText.Should().NotContain("Aktivierungsprobe", "der Devin-spezifische Probentext gilt nicht für die versionsfeste Copilot CLI");
        sut.ProcessingModeHintText.Should().Contain("Copilot");
    }

    /// <summary>Während der Devin-Probe ist der Wartezustand sichtbar: Speichern und Pluginwechsel
    /// sind deaktiviert und die Abbruchschaltfläche wirksam; nach dem Ende normalisiert sich der Zustand.</summary>
    [Fact]
    public async Task SaveAsync_DevinProbe_ShowsWaitStateAndDisablesSaveAndSelection()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var (sut, certification, probeGate) = CreateDevinProbeSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedProcessingMode = ScmProcessingModeOption.Smart;
        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == "devin-acp");
        sut.IsCertificationProbeRunning.Should().BeFalse();

        var saveTask = ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await WaitForAsync(() => probeGate.IsProbeEntered, "der Probe-Eintritt der Zertifizierung");
        await WaitForAsync(() => sut.IsCertificationProbeRunning, "den sichtbaren Wartezustand");

        sut.IsCertificationProbeRunning.Should().BeTrue();
        sut.CertificationProbeWaitText.Should().Contain("3 Minuten");
        sut.IsOrchestrationPluginSelectionEnabled.Should().BeFalse("der Pluginwechsel ist während der Probe gesperrt");
        sut.SaveCommand.CanExecute(null).Should().BeFalse("Speichern ist während der Probe gesperrt");
        sut.DiscardCommand.CanExecute(null).Should().BeFalse("Verwerfen ist während der Probe gesperrt — kein concurrent Reload des Dialogzustands");
        sut.CancelCertificationProbeCommand.CanExecute(null).Should().BeTrue();

        probeGate.ReleaseProbe();
        await saveTask;

        sut.IsCertificationProbeRunning.Should().BeFalse();
        sut.IsOrchestrationPluginSelectionEnabled.Should().BeTrue();
        sut.DiscardCommand.CanExecute(null).Should().BeTrue("nach dem Ende der Probe ist Verwerfen wieder ausführbar");
        sut.ErrorMessage.Should().BeNull();
    }

    /// <summary>`Probe abbrechen` löst den probe-eigenen CancellationToken der geteilten Probe aus:
    /// kontrollierte Beendigung ohne Ergebnis, persistierte Auswahl unverändert, verständlicher
    /// Wartezustands-Reset und eine erneute Probe beim nächsten Speichern.</summary>
    [Fact]
    public async Task SettingsViewModel_CancelProbe_AbortsSharedProbeWithoutResultAndKeepsSelection()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var (sut, certification, probeGate) = CreateDevinProbeSut();
        probeGate.CancellationCompletionDelay = TimeSpan.FromMilliseconds(250);
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedProcessingMode = ScmProcessingModeOption.Smart;
        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == "devin-acp");
        sut.ScmTriggerKeyword = "#abbruch-nicht-speichern";

        var saveTask = ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await WaitForAsync(() => probeGate.IsProbeEntered, "der Probe-Eintritt der Zertifizierung");
        await WaitForAsync(() => sut.IsCertificationProbeRunning, "den sichtbaren Wartezustand");

        sut.CancelCertificationProbeCommand.Execute(null);

        sut.CancelCertificationProbeCommand.CanExecute(null).Should().BeFalse(
            "nach dem ersten Klick ist der Abbruch bereits angefordert und die Schaltfläche nicht erneut ausführbar");
        sut.CertificationProbeWaitText.Should().Contain("wird abgebrochen",
            "die Anwenderin erhält sofort eine sichtbare Bestätigung des Abbruchwunsches");
        sut.CertificationProbeWaitText.Should().NotContain("3 Minuten",
            "der reguläre Wartetext wird nach dem Abbruchwunsch nicht weiter unverändert angezeigt");
        sut.IsCertificationProbeRunning.Should().BeTrue(
            "der kontrollierte Abschluss der Probe läuft noch — erst danach wird der Wartezustand zurückgesetzt");
        await saveTask;

        probeGate.CancelObserved.Should().BeTrue("die Abbruchschaltfläche muss den probe-eigenen Token der geteilten Probe auslösen");
        probeGate.ProbeCompletedWithResult.Should().BeFalse("ein Abbruch erzeugt niemals ein Ergebnis");
        sut.IsCertificationProbeRunning.Should().BeFalse("der Wartezustand wird verständlich zurückgesetzt");
        sut.IsOrchestrationPluginSelectionEnabled.Should().BeTrue();
        sut.ErrorMessage.Should().BeNull("der bewusste Abbruch ist kein Fehler und darf nicht als rote Fehlermeldung erscheinen");
        sut.SuccessMessage.Should().Contain("abgebrochen");
        sut.SuccessMessage.Should().Contain("nichts gespeichert");
        (await _settingService.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring, "die Auswahl bleibt beim Abbruch unverändert");
        (await _settingService.GetScmOrchestrationPluginIdAsync(TestContext.Current.CancellationToken))
            .Should().Be(AppSettingService.DefaultOrchestrationPluginId, "die persistierte Plugin-Auswahl bleibt beim Abbruch unverändert");
        (await _settingService.GetSettingAsync(AppSettingService.ScmTriggerKeywordKey, TestContext.Current.CancellationToken))
            .Should().BeNull("auch unabhängige Einstellungen werden beim abgebrochenen Speichern nicht übernommen");

        // Erneutes Speichern startet eine neue Probe; diesmal läuft sie kontrolliert zu Ende.
        var secondSave = ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await WaitForAsync(() => probeGate.ProbeEnterCount >= 2, "die erneute Probe nach dem Abbruch");
        probeGate.ReleaseProbe();
        await secondSave;
        probeGate.ProbeEnterCount.Should().Be(2);
        (await _settingService.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.SmartOrchestration);
    }

    /// <summary>Bei bereits wirksamem smartem Modus (Copilot) und fehlgeschlagener Devin-Probe beim
    /// Pluginwechsel lautet die Fehlerüberschrift auf den Pluginwechsel und benennt den unverändert
    /// weiterlaufenden Bestandsbetrieb — niemals „kann nicht aktiviert werden", denn die smarte
    /// Orchestrierung ist längst aktiviert und bleibt es auch.</summary>
    [Fact]
    public async Task SaveAsync_PluginSwitchDeniedInActiveSmartMode_HeadingNamesPluginSwitchNotActivation()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        await _settingService.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await _settingService.SetScmOrchestrationPluginIdAsync(AppSettingService.DefaultOrchestrationPluginId, TestContext.Current.CancellationToken);
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 1, 0, true,
            [
                new GitHubAppAdminConnectionSummary(Guid.NewGuid(), "app", 12, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true),
            ])));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(new GitHubAppAdminMigrationDiagnostics(
            [
                new GitHubAppAdminConnectionMigrationDiagnostics(
                    Guid.NewGuid(), "app", 12, true, "app", null, false,
                    [new GitHubAppAdminMigrationEventTypeState("issues", true, true, true, true, [])]),
            ], [])));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.GetCertifiedPlugins()).Returns([
            new OrchestrationPluginOption(AppSettingService.DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125", IsVersionPinned: true),
            new OrchestrationPluginOption("devin-acp", OrchestrationPluginDisplayNames.Devin, string.Empty, IsVersionPinned: false)]);
        certification.Setup(x => x.ValidateAsync("devin-acp", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Die Devin-Installation hat den erforderlichen internen Werkzeugaufruf nicht ausgeführt."));
        var modeService = new ScmProcessingModeService(
            _db,
            _settingService,
            admin.Object,
            certification.Object,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());
        var sut = CreateSut(modeService, new OrchestrationPromptService(_db, NullLogger<OrchestrationPromptService>.Instance), certification.Object);
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == "devin-acp");

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("Wechsel des Orchestrierungs-Plugins konnte nicht durchgeführt werden",
            "im bereits wirksamen smarten Modus ist der fehlgeschlagene Vorgang der Pluginwechsel");
        sut.ErrorMessage.Should().Contain("bisherige smarte Betrieb bleibt unverändert");
        sut.ErrorMessage.Should().NotContain("kann nicht aktiviert werden",
            "die smarte Orchestrierung ist längst aktiviert — die Überschrift darf keine fehlgeschlagene Aktivierung behaupten");
        (await _settingService.GetScmOrchestrationPluginIdAsync(TestContext.Current.CancellationToken))
            .Should().Be(AppSettingService.DefaultOrchestrationPluginId, "die wirksame Plugin-Auswahl bleibt beim Fehlschlag unverändert");
    }

    /// <summary>Die Gate-Verweigerungsgründe sind entdoppelt: Das Fehlerbanner trägt nur die
    /// Überschrift mit Verweis auf den Abschnitt Verarbeitungsmodus, die vollständige Aufzählung
    /// steht ausschließlich inline — mit einheitlichen Aufzählungspunkten ab der ersten Zeile.</summary>
    [Fact]
    public async Task SaveAsync_SmartActivationDenied_BannerHasOnlyHeadingAndInlineReasonsHaveUniformBullets()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(GitHubAppAdminErrorKind.ServerUnavailable, "Status-Server nicht erreichbar"));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Error(GitHubAppAdminErrorKind.ServerUnavailable, "Diagnose nicht erreichbar"));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.GetCertifiedPlugins()).Returns([
            new OrchestrationPluginOption(AppSettingService.DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125")]);
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Copilot-Version ist nicht zertifiziert"));
        var modeService = new ScmProcessingModeService(
            _db,
            _settingService,
            admin.Object,
            certification.Object,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());
        var sut = CreateSut(modeService, new OrchestrationPromptService(_db, NullLogger<OrchestrationPromptService>.Instance), certification.Object);
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedProcessingMode = ScmProcessingModeOption.Smart;

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().Contain("Smarte Orchestrierung kann nicht aktiviert werden");
        sut.ErrorMessage.Should().Contain("Verarbeitungsmodus", "das Banner verweist auf die Stelle der vollständigen Gründe");
        sut.ErrorMessage.Should().NotContain("Copilot-Version ist nicht zertifiziert",
            "die vollständige Aufzählung ist entdoppelt und steht nicht mehr zusätzlich im Banner");
        sut.ErrorMessage.Should().NotContain("• ", "das Banner enthält keine Aufzählung mehr");
        sut.SmartOrchestrationGateText.Should().StartWith("• ",
            "der erste Grund trägt denselben Aufzählungspunkt wie alle folgenden");
        var reasonLines = sut.SmartOrchestrationGateText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        reasonLines.Should().OnlyContain(line => line.StartsWith("• ", StringComparison.Ordinal),
            "jede Zeile der inline Aufzählung trägt einheitlich einen Aufzählungspunkt");
        reasonLines.Length.Should().BeGreaterThan(1, "die Verweigerung umfasst mehrere Gründe");
    }

    /// <summary>Verweigerung-gefolgt-von-Erfolg-Sequenz: Nach einer erfolgreichen Aktivierung
    /// dürfen die Verweigerungsgründe des vorherigen fehlgeschlagenen Versuchs nicht stehen
    /// bleiben — der Gate-Bereich zeigt wieder die neutrale Voraussetzungszeile ohne
    /// Warnfärbung und ohne Gate-Diagnose, weil die überholten Fehler sonst unmittelbar neben
    /// der Erfolgsmeldung lägen.</summary>
    [Fact]
    public async Task SaveAsync_SmartActivationSuccessAfterPreviousDenial_ResetsGateDisplayToNeutral()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 1, 0, true,
            [
                new GitHubAppAdminConnectionSummary(Guid.NewGuid(), "app", 12, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true),
            ])));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(new GitHubAppAdminMigrationDiagnostics(
            [
                new GitHubAppAdminConnectionMigrationDiagnostics(
                    Guid.NewGuid(), "app", 12, true, "app", null, false,
                    [new GitHubAppAdminMigrationEventTypeState("issues", true, true, true, true, [])]),
            ], [])));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.GetCertifiedPlugins()).Returns([
            new OrchestrationPluginOption(AppSettingService.DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125")]);
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Copilot-Version ist nicht zertifiziert", CheckId: "executable-certification-failed"));
        var modeService = new ScmProcessingModeService(
            _db,
            _settingService,
            admin.Object,
            certification.Object,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());
        var sut = CreateSut(modeService, new OrchestrationPromptService(_db, NullLogger<OrchestrationPromptService>.Instance), certification.Object);
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedProcessingMode = ScmProcessingModeOption.Smart;

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.SmartOrchestrationGateText.Should().StartWith("• ", "die Verweigerung zeigt ihre Gründe als Aufzählung");
        sut.SmartOrchestrationGateText.Should().Contain("Copilot-Version ist nicht zertifiziert");
        sut.IsProcessingModeWarning.Should().BeTrue("die Verweigerung färbt den Modus-Hinweis als Warnung");
        sut.SmartOrchestrationGateDiagnosticsText.Should().Contain("executable-certification-failed");

        // Die Anwenderin behebt die Ursache (hier: die zertifizierte Installation liegt vor)
        // und speichert erneut — die Probe besteht nun.
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().BeNull("die zweite Aktivierung gelingt");
        sut.SmartOrchestrationGateText.Should().Contain("Voraussetzungen",
            "nach dem Erfolg steht wieder die neutrale Voraussetzungszeile im Gate-Bereich");
        sut.SmartOrchestrationGateText.Should().NotContain("Copilot-Version ist nicht zertifiziert",
            "überholte Verweigerungsgründe verschwinden mit der erfolgreichen Aktivierung");
        sut.SmartOrchestrationGateText.Should().NotStartWith("• ",
            "keine Fehleraufzählung neben der Erfolgsmeldung");
        sut.IsProcessingModeWarning.Should().BeFalse("die Warnfärbung endet mit der erfolgreichen Aktivierung");
        sut.SmartOrchestrationGateDiagnosticsText.Should().BeNull("die überholte Gate-Diagnose ist gegenstandslos");
    }

    /// <summary>Unveränderter bereits wirksamer smarter Devin-Modus: Beim Speichern unabhängiger
    /// Einstellungen läuft weder das Gate noch eine Probe — der Wartezustand samt Abbruchschaltfläche
    /// darf niemals als Scheinaktion aufblenden.</summary>
    [Fact]
    public async Task SaveAsync_UnchangedActiveSmartDevinMode_NeverShowsProbeWaitState()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        await _settingService.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await _settingService.SetScmOrchestrationPluginIdAsync("devin-acp", TestContext.Current.CancellationToken);
        var (sut, certification, probeGate) = CreateDevinProbeSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedProcessingMode.Should().Be(ScmProcessingModeOption.Smart);
        sut.SelectedOrchestrationPlugin?.PluginId.Should().Be("devin-acp");
        var waitStateObserved = false;
        sut.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.IsCertificationProbeRunning) && sut.IsCertificationProbeRunning)
                waitStateObserved = true;
        };
        sut.ScmTriggerKeyword = "#unabhaengige-einstellung";

        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        waitStateObserved.Should().BeFalse("ohne Modus- oder Pluginwechsel läuft keine Probe — ein Wartehinweis wäre eine Scheinaktion");
        probeGate.ProbeEnterCount.Should().Be(0, "das Gate wird bei unveränderter wirksamer Auswahl nicht durchlaufen");
        sut.IsCertificationProbeRunning.Should().BeFalse();
        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetSettingAsync(AppSettingService.ScmTriggerKeywordKey, TestContext.Current.CancellationToken))
            .Should().Be("#unabhaengige-einstellung", "das unabhängige Speichern funktioniert ohne jede Probe");
    }

    /// <summary>Pluginwechsel im bereits wirksamen smarten Modus auf Devin: Das Gate ist erforderlich,
    /// der Wartezustand erscheint ehrlich — diesmal als reale Probe.</summary>
    [Fact]
    public async Task SaveAsync_PluginSwitchToDevinInActiveSmartMode_ShowsProbeWaitState()
    {
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        await _settingService.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await _settingService.SetScmOrchestrationPluginIdAsync(AppSettingService.DefaultOrchestrationPluginId, TestContext.Current.CancellationToken);
        var (sut, certification, probeGate) = CreateDevinProbeSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == "devin-acp");

        var saveTask = ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await WaitForAsync(() => probeGate.IsProbeEntered, "der Probe-Eintritt des Pluginwechsels");
        await WaitForAsync(() => sut.IsCertificationProbeRunning, "der sichtbare Wartezustand des Pluginwechsels");

        sut.IsCertificationProbeRunning.Should().BeTrue("der Pluginwechsel erfordert das Gate — hier läuft eine echte Probe");

        // Kontrollierter Abbruch statt Release: Der koordinierte Sessionmanager-Abschluss des
        // Pluginwechsels ist Gegenstand der Service-Ebene; hier zählt allein der ehrliche Wartezustand.
        sut.CancelCertificationProbeCommand.Execute(null);
        await saveTask;
        sut.IsCertificationProbeRunning.Should().BeFalse();
        sut.ErrorMessage.Should().BeNull("der bewusste Abbruch ist kein Fehler");
        sut.SuccessMessage.Should().Contain("abgebrochen");
    }

    private sealed class ControlledProbeGate
    {
        private readonly object _sync = new();
        private readonly List<CancellationTokenSource> _probeTokens = [];
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsProbeEntered => ProbeEnterCount > 0;
        public int ProbeEnterCount { get; private set; }
        public bool CancelObserved { get; private set; }
        public bool ProbeCompletedWithResult { get; private set; }
        public TimeSpan CancellationCompletionDelay { get; set; } = TimeSpan.Zero;

        public async Task<OrchestrationPluginCertificationResult> RunProbeAsync(CancellationToken ct)
        {
            var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock (_sync)
            {
                ProbeEnterCount++;
                _probeTokens.Add(probeCts);
            }
            try
            {
                // Ehrlich cancellable Probe: Sie wartet entweder auf die Testfreigabe oder auf den
                // probe-eigenen Abbruch — genau wie die produktive geteilte Aktivierungsprobe.
                await _release.Task.WaitAsync(probeCts.Token);
                ProbeCompletedWithResult = true;
                return new OrchestrationPluginCertificationResult(true, null);
            }
            catch (OperationCanceledException) when (probeCts.IsCancellationRequested && CancellationCompletionDelay > TimeSpan.Zero)
            {
                // Simulierter kontrollierter Teardown nach dem Abbruchsignal: Währenddessen muss
                // die UI bereits den angeforderten Abbruch anzeigen, aber noch nicht abgeschlossen sein.
                await Task.Delay(CancellationCompletionDelay);
                throw;
            }
            finally
            {
                lock (_sync)
                {
                    _probeTokens.Remove(probeCts);
                }
                probeCts.Dispose();
            }
        }

        public void CancelActiveProbe()
        {
            CancellationTokenSource[] tokens;
            lock (_sync)
            {
                CancelObserved = true;
                tokens = _probeTokens.ToArray();
            }
            foreach (var token in tokens)
                token.Cancel();
        }

        public void ReleaseProbe() => _release.TrySetResult();
    }

    private (SettingsViewModel Sut, Mock<IOrchestrationPluginCertificationService> Certification, ControlledProbeGate Gate) CreateDevinProbeSut()
    {
        var gate = new ControlledProbeGate();
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 1, 0, true,
            [
                new GitHubAppAdminConnectionSummary(Guid.NewGuid(), "app", 12, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true),
            ])));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(new GitHubAppAdminMigrationDiagnostics(
            [
                new GitHubAppAdminConnectionMigrationDiagnostics(
                    Guid.NewGuid(), "app", 12, true, "app", null, false,
                    [new GitHubAppAdminMigrationEventTypeState("issues", true, true, true, true, [])]),
            ], [])));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.GetCertifiedPlugins()).Returns([
            new OrchestrationPluginOption(AppSettingService.DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125", IsVersionPinned: true),
            new OrchestrationPluginOption("devin-acp", OrchestrationPluginDisplayNames.Devin, string.Empty, IsVersionPinned: false)]);
        certification.Setup(x => x.ValidateAsync("devin-acp", It.IsAny<CancellationToken>()))
            .Returns<string?, CancellationToken>((_, ct) => gate.RunProbeAsync(ct));
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        certification.Setup(x => x.CancelActiveProbe()).Callback(gate.CancelActiveProbe);
        var modeService = new ScmProcessingModeService(
            _db,
            _settingService,
            admin.Object,
            certification.Object,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());
        var sut = CreateSut(modeService, new OrchestrationPromptService(_db, NullLogger<OrchestrationPromptService>.Instance), certification.Object);
        return (sut, certification, gate);
    }

    private static async Task WaitForAsync(Func<bool> condition, string description, int timeoutMilliseconds = 10000)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Die Bedingung '{description}' trat nicht innerhalb von {timeoutMilliseconds} ms ein.");
            await Task.Delay(25);
        }
    }
}


/// <summary>In-Memory Credential Store für SettingsViewModel-Tests.</summary>
internal sealed class InMemoryCredentialStoreForSettings : ICredentialStore
{
    private readonly Dictionary<string, string> _store = new();

    public string? GetCredential(string key) => _store.TryGetValue(key, out var v) ? v : null;
    /// <summary>SetCredential.</summary>
    public void SetCredential(string key, string value) => _store[key] = value;
    /// <summary>DeleteCredential.</summary>
    public void DeleteCredential(string key) => _store.Remove(key);
}

internal sealed class TestCliPlugin : CliAiPluginBase
{
    public TestCliPlugin(string pluginName, string pluginPrefix)
    {
        PluginName = pluginName;
        PluginPrefix = pluginPrefix;
        ProviderFilePrefix = pluginPrefix;
    }

    public override string ProviderFilePrefix { get; }
    public override string PluginName { get; }
    public override string PluginPrefix { get; }
    public override PluginType PluginType => PluginType.DevelopmentAutomation;
    public override IReadOnlyList<PluginSettingGroup> GetSettingGroups() => [];
    public override bool SupportsSessionContinuation() => false;
    public override Task<bool> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(true);

    protected override ProcessStartInfo BuildProcessStartInfo(string localRepoPath, string? parameter)
        => new("test") { WorkingDirectory = localRepoPath };
}
