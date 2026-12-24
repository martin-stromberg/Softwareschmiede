using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Fokussierte Tests der phasengetrennten Wartezustände beim Pluginwechsel im bereits
/// wirksamen smarten Modus: Die Abbruchschaltfläche gehört ausschließlich der echten
/// Kompatibilitätsprobe; nach dem verbindlichen Gate-Erfolg tritt der neutrale, nicht mehr
/// abbruchbare Übergangszustand der koordinierten Beendigung an ihre Stelle — in beiden
/// Wechselrichtungen. Der Übergang wird über einen echten <see cref="ProjectOrchestrationSessionManager"/>
/// ohne aktive Hosts geführt; dessen Commit-Rescan wird über den vorhandenen internen
/// Testeingriffspunkt kontrolliert angehalten, damit die Übergangsphase deterministisch
/// beobachtbar ist statt zeitlich zufällig.</summary>
public sealed class SettingsViewModelTests_PluginSwitchWaitState : IDisposable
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
    private readonly List<IDisposable> _disposables = [];

    /// <summary>SettingsViewModelTests_PluginSwitchWaitState.</summary>
    public SettingsViewModelTests_PluginSwitchWaitState()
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
        _pluginManagerMock.Setup(m => m.GetSourceCodeManagementPlugins()).Returns([]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([]);
        _pluginActivationService = new PluginActivationService(_settingService, _pluginManagerMock.Object, NullLogger<PluginActivationService>.Instance);
        _credentialStore = new InMemoryCredentialStoreForSettings();
        _pluginSettingsService = new PluginSettingsService(_credentialStore, NullLogger<PluginSettingsService>.Instance);
        _promptTemplatesService = new PromptTemplateService(_db, NullLogger<PromptTemplateService>.Instance);
    }

    /// <summary>Dispose.</summary>
    public void Dispose()
    {
        foreach (var disposable in _disposables)
            disposable.Dispose();
        _db.Dispose();
    }

    /// <summary>Pluginwechsel von Copilot auf Devin im aktiven smarten Modus: Während der echten
    /// Probe sind Probe-Wartetext und Abbruchschaltfläche wirksam; sobald das Gate verbindlich
    /// bestanden ist, endet die abbruchbare Probefase — die Schaltfläche ist nicht mehr ausführbar,
    /// der Text benennt die tatsächliche Übergangsphase ohne falsche Probezusage und ohne falsche
    /// exakte Obergrenze, und der Wechsel wird vollständig wirksam.</summary>
    [Fact]
    public async Task SaveAsync_PluginSwitchToDevin_ProbePhaseEndsWithGateAndTransitionIsNotCancellable()
    {
        await _settingService.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await _settingService.SetScmOrchestrationPluginIdAsync(AppSettingService.DefaultOrchestrationPluginId, TestContext.Current.CancellationToken);
        var (sut, gate, commitGate) = CreateSwitchCapableSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == "devin-acp");

        var saveTask = ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await WaitForAsync(() => gate.IsProbeEntered, "der Probe-Eintritt des Pluginwechsels");
        await WaitForAsync(() => sut.IsCertificationProbeRunning, "der sichtbare Probewartezustand");

        sut.CancelCertificationProbeCommand.CanExecute(null).Should().BeTrue(
            "während der echten Probe ist der kontrollierte Abbruch weiterhin wirksam");
        sut.CertificationProbeWaitText.Should().Contain("3 Minuten",
            "während der echten Probe ist die Probezusage mit ihrer ehrlichen Obergrenze zutreffend");

        gate.ReleaseProbe();
        await WaitForAsync(() => commitGate.IsEntered, "der kontrolliert angehaltene Commit des Pluginwechsels");
        await WaitForAsync(() => sut.IsPluginSwitchTransitionRunning && !sut.IsCertificationProbeRunning,
            "der Übergangszustand nach dem verbindlichen Gate-Erfolg");

        sut.IsCertificationProbeRunning.Should().BeFalse("die Probe ist abgeschlossen — ihre Phase ist vorbei");
        sut.IsPluginSwitchTransitionRunning.Should().BeTrue("die koordinierte Beendigung läuft noch");
        sut.CancelCertificationProbeCommand.CanExecute(null).Should().BeFalse(
            "ein späterer Klick darf den atomaren Pluginwechsel nicht mehr halb abbrechen");
        sut.CertificationProbeWaitText.Should().Contain("kontrolliert beendet",
            "der Wartezustand benennt die tatsächliche Phase ehrlich");
        sut.CertificationProbeWaitText.Should().NotContain("3 Minuten",
            "die Probezusage darf in der Beendigungsphase nicht weiterstehen");
        sut.CertificationProbeWaitText.Should().NotContain("Kompatibilitätsprobe",
            "die Beendigungsphase ist keine Probe mehr");
        sut.IsOrchestrationPluginSelectionEnabled.Should().BeFalse("der Pluginwechsel bleibt während des Übergangs gesperrt");
        sut.SaveCommand.CanExecute(null).Should().BeFalse("Speichern bleibt während des Übergangs gesperrt");
        sut.DiscardCommand.CanExecute(null).Should().BeFalse("Verwerfen bleibt während des Übergangs gesperrt — kein concurrent Reload");

        commitGate.Release();
        await saveTask;

        sut.IsPluginSwitchTransitionRunning.Should().BeFalse("nach dem Abschluss normalisiert sich der Zustand");
        sut.IsCertificationProbeRunning.Should().BeFalse();
        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetScmOrchestrationPluginIdAsync(TestContext.Current.CancellationToken))
            .Should().Be("devin-acp", "der vollzogene Wechsel wurde atomar persistiert");
    }

    /// <summary>Pluginwechsel weg von Devin (Devin → Copilot) im aktiven smarten Modus: Es läuft
    /// keine Probe — die abbruchbare Probefase darf niemals aufblenden — aber derselbe neutrale
    /// Übergangs-Wartezustand erscheint während der koordinierten Beendigung auch in dieser
    /// Richtung; die Abbruchschaltfläche bleibt durchgehend wirkungslos.</summary>
    [Fact]
    public async Task SaveAsync_PluginSwitchAwayFromDevin_ShowsTransitionWaitStateWithoutProbeOrCancel()
    {
        await _settingService.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await _settingService.SetScmOrchestrationPluginIdAsync("devin-acp", TestContext.Current.CancellationToken);
        var (sut, gate, commitGate) = CreateSwitchCapableSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == AppSettingService.DefaultOrchestrationPluginId);
        var probeStateObserved = false;
        sut.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.IsCertificationProbeRunning) && sut.IsCertificationProbeRunning)
                probeStateObserved = true;
        };

        var saveTask = ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await WaitForAsync(() => commitGate.IsEntered, "der kontrolliert angehaltene Commit des Pluginwechsels");
        await WaitForAsync(() => sut.IsPluginSwitchTransitionRunning, "der neutrale Übergangs-Wartezustand");

        sut.IsPluginSwitchTransitionRunning.Should().BeTrue(
            "die koordinierte Beendigung läuft auch beim Wechsel weg von Devin sichtbar");
        sut.CertificationProbeWaitText.Should().Contain("kontrolliert beendet",
            "der neutrale Übergangstext benennt die tatsächliche Phase");
        sut.CertificationProbeWaitText.Should().NotContain("Kompatibilitätsprobe",
            "weg von Devin läuft keine Probe — der Text darf keine vortäuschen");
        sut.CancelCertificationProbeCommand.CanExecute(null).Should().BeFalse(
            "ohne Probe gibt es nichts abzubrechen — die Schaltfläche bleibt wirkungslos");
        sut.IsOrchestrationPluginSelectionEnabled.Should().BeFalse("der Pluginwechsel ist während des Übergangs gesperrt");
        sut.SaveCommand.CanExecute(null).Should().BeFalse("Speichern ist während des Übergangs gesperrt");
        sut.DiscardCommand.CanExecute(null).Should().BeFalse("Verwerfen ist während des Übergangs gesperrt — kein concurrent Reload");

        commitGate.Release();
        await saveTask;

        probeStateObserved.Should().BeFalse(
            "die Probefase wurde in dieser Richtung zu keinem Zeitpunkt vorgetäuscht");
        gate.ProbeEnterCount.Should().Be(0, "die Devin-Probe läuft beim Wechsel zu Copilot nicht");
        sut.IsPluginSwitchTransitionRunning.Should().BeFalse("nach dem Abschluss normalisiert sich der Zustand");
        sut.ErrorMessage.Should().BeNull();
        (await _settingService.GetScmOrchestrationPluginIdAsync(TestContext.Current.CancellationToken))
            .Should().Be(AppSettingService.DefaultOrchestrationPluginId, "der vollzogene Wechsel wurde atomar persistiert");
    }

    /// <summary>Richtet die reine Devin-Executable-Pfadänderung im wirksamen smarten Devin-Betrieb
    /// ein: persistierter smart-er Modus mit devin-acp, alter Pfad im Zugangsdatenspeicher und das
    /// Devin-KI-Plugin mit einem geänderten ExecutablePath-Formularwert. Rückgabe: der neue,
    /// noch nicht persistierte Pfad.</summary>
    private async Task<string> ArrangeDevinExecutablePathChangeAsync(SettingsViewModel sut, string newPath)
    {
        const string oldPath = @"C:\devin\alt\devin.exe";
        await _settingService.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await _settingService.SetScmOrchestrationPluginIdAsync("devin-acp", TestContext.Current.CancellationToken);
        _credentialStore.SetCredential("Softwareschmiede.Devin.ExecutablePath", oldPath);

        var executableField = new PluginSettingField("ExecutablePath", "Devin-Executable", PluginSettingFieldType.FilePath);
        var devinPluginMock = new Mock<IAiPlugin>();
        devinPluginMock.Setup(p => p.PluginName).Returns("Devin");
        devinPluginMock.Setup(p => p.PluginPrefix).Returns("Softwareschmiede.Devin");
        devinPluginMock.Setup(p => p.PluginType).Returns(PluginType.DevelopmentAutomation);
        devinPluginMock.Setup(p => p.GetSettingGroups()).Returns(
            [new PluginSettingGroup("Devin", [executableField])]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([devinPluginMock.Object]);

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.AiPluginSelectedCommand.Execute(devinPluginMock.Object);
        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == "devin-acp");
        var entry = sut.SelectedPluginSettings.SelectMany(g => g.Entries).Single(e => e.Field.Key == "ExecutablePath");
        entry.Value.Should().Be(oldPath, "das Formular startet mit dem persistierten Pfad");
        entry.Value = newPath;
        return newPath;
    }

    /// <summary>Reine Pfadänderung im aktiven smarten Devin-Betrieb: Der Probe-Wartetext benennt
    /// Grund (geänderte Installation) und Folge (kontrollierter Neuaufbau der Sessions), damit die
    /// Abbruchentscheidung informiert möglich ist; der Übergangstext spricht von der geänderten
    /// Devin-Installation statt von einem Pluginwechsel, den die Anwenderin gar nicht vorgenommen hat.</summary>
    [Fact]
    public async Task SaveAsync_DevinExecutablePathOnlyChange_UsesPathChangeTextsInsteadOfPluginSwitchTexts()
    {
        var (sut, gate, commitGate) = CreateSwitchCapableSut();
        await ArrangeDevinExecutablePathChangeAsync(sut, @"C:\devin\neu\devin.exe");

        var saveTask = ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await WaitForAsync(() => gate.IsProbeEntered, "der Probe-Eintritt der Pfadänderung");
        await WaitForAsync(() => sut.IsCertificationProbeRunning, "der sichtbare Probewartezustand");

        sut.CertificationProbeWaitText.Should().Contain("weil Sie die Devin-Installation geändert haben",
            "die Abbruchentscheidung ist nur informiert möglich, wenn der Grund der Probe genannt wird");
        sut.CertificationProbeWaitText.Should().Contain("neu aufgebaut",
            "der Probe-Wartetext benennt die Folge — den kontrollierten Neuaufbau der Sessions");
        sut.CertificationProbeWaitText.Should().Contain("3 Minuten", "die ehrliche Obergrenze bleibt benannt");

        gate.ReleaseProbe();
        await WaitForAsync(() => commitGate.IsEntered, "der kontrolliert angehaltene Commit");
        await WaitForAsync(() => sut.IsPluginSwitchTransitionRunning && !sut.IsCertificationProbeRunning,
            "der Übergangszustand nach dem verbindlichen Gate-Erfolg");

        sut.CertificationProbeWaitText.Should().Contain("Die Devin-Installation wurde geändert",
            "die reine Pfadänderung ist kein Pluginwechsel — der Übergangstext benennt die tatsächliche Ursache");
        sut.CertificationProbeWaitText.Should().NotContain("Pluginwechsel läuft",
            "die Anwenderin hat das Plugin nicht gewechselt — der Text darf das nicht behaupten");

        commitGate.Release();
        await saveTask;

        sut.ErrorMessage.Should().BeNull();
        _credentialStore.GetCredential("Softwareschmiede.Devin.ExecutablePath")
            .Should().Be(@"C:\devin\neu\devin.exe", "der neue Pfad wurde atomar wirksam persistiert");
    }

    /// <summary>Scheitert die Prüfung der reinen Pfadänderung, benennt das Fehlerbanner die
    /// gescheiterte Änderung der Devin-Installation — nicht einen Pluginwechsel, der nie
    /// beabsichtigt war; der bisherige Betrieb bleibt unverändert.</summary>
    [Fact]
    public async Task SaveAsync_DevinExecutablePathOnlyChangeProbeFailure_NamesPathChangeInErrorInsteadOfPluginSwitch()
    {
        var (sut, gate, commitGate) = CreateSwitchCapableSut();
        gate.FailureReason = "Die Installation antwortet nicht wie erwartet.";
        await ArrangeDevinExecutablePathChangeAsync(sut, @"C:\devin\neu\devin.exe");

        gate.ReleaseProbe();
        commitGate.Release();
        await ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();

        sut.ErrorMessage.Should().NotBeNull();
        sut.ErrorMessage.Should().Contain("Die Änderung der Devin-Installation konnte nicht durchgeführt werden",
            "das Fehlerbanner benennt die tatsächlich gescheiterte Pfadänderung");
        sut.ErrorMessage.Should().NotContain("Wechsel des Orchestrierungs-Plugins",
            "die Anwenderin hat kein Plugin gewechselt — die falsche Einordnung würde Fehlbedienung suggerieren");
        _credentialStore.GetCredential("Softwareschmiede.Devin.ExecutablePath")
            .Should().Be(@"C:\devin\alt\devin.exe", "die bisherige Installation bleibt unverändert wirksam");
    }

    /// <summary>Der Wirksamkeitshinweis der reinen Pfadänderung steht bereits am Executable-Pfad-Eingabefeld,
    /// bevor die Anwenderin speichert — nicht erst in der Erfolgsmeldung nach dem nicht mehr abbrechbaren Vorgang.</summary>
    [Fact]
    public async Task DevinExecutablePathField_CarriesSessionRenewalHintInDescription()
    {
        var (sut, _, _) = CreateSwitchCapableSut();
        var executableField = new PluginSettingField("ExecutablePath", "Devin-Executable", PluginSettingFieldType.FilePath);
        var devinPluginMock = new Mock<IAiPlugin>();
        devinPluginMock.Setup(p => p.PluginName).Returns("Devin");
        devinPluginMock.Setup(p => p.PluginPrefix).Returns("Softwareschmiede.Devin");
        devinPluginMock.Setup(p => p.PluginType).Returns(PluginType.DevelopmentAutomation);
        devinPluginMock.Setup(p => p.GetSettingGroups()).Returns(
            [new PluginSettingGroup("Devin", [executableField])]);
        _pluginManagerMock.Setup(m => m.GetDevelopmentAutomationPlugins()).Returns([devinPluginMock.Object]);

        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();
        sut.AiPluginSelectedCommand.Execute(devinPluginMock.Object);

        var entry = sut.SelectedPluginSettings.SelectMany(g => g.Entries).Single(e => e.Field.Key == "ExecutablePath");
        entry.Field.Description.Should().NotBeNullOrWhiteSpace("das Feld trägt den Wirksamkeitshinweis");
        entry.Field.Description.Should().Contain("kontrolliert beendet und mit der neuen Installation neu aufgebaut",
            "der Hinweis benennt den kontrollierten Neuaufbau der laufenden Orchestrierungsarbeit");
        entry.Field.Key.Should().Be("ExecutablePath", "die Feldkopie behält denselben Persistenzschlüssel");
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

    /// <summary>Ehrlich cancellable, kontrollierte Probe: Sie wartet entweder auf die Testfreigabe
    /// oder auf den probe-eigenen Abbruch — genau wie die produktive geteilte Aktivierungsprobe.</summary>
    private sealed class ControlledProbeGate
    {
        private readonly object _sync = new();
        private readonly List<CancellationTokenSource> _probeTokens = [];
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsProbeEntered => ProbeEnterCount > 0;
        public int ProbeEnterCount { get; private set; }

        /// <summary>Optionaler Verweigerungsgrund: Ist er gesetzt, endet die Probe nach der
        /// Testfreigabe fail-closed statt erfolgreich.</summary>
        public string? FailureReason { get; set; }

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
                await _release.Task.WaitAsync(probeCts.Token);
                return FailureReason is null
                    ? new OrchestrationPluginCertificationResult(true, null)
                    : new OrchestrationPluginCertificationResult(false, FailureReason);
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
                tokens = _probeTokens.ToArray();
            }
            foreach (var token in tokens)
                token.Cancel();
        }

        public void ReleaseProbe() => _release.TrySetResult();
    }

    /// <summary>Übergangstor des Commit-Rescans: Hält die Übergangsphase deterministisch an,
    /// bis der Test sie beobachtet hat und freigibt.</summary>
    private sealed class ControlledCommitGate
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsEntered { get; private set; }

        public async Task EnterAndWaitAsync()
        {
            IsEntered = true;
            await _release.Task;
        }

        public void Release() => _release.TrySetResult();
    }

    /// <summary>Sichtbare Statuszeile des wirksamen gespeicherten Modus: Beim Laden zeigt sie den
    /// persistierten Modus samt Plugin-Anzeigename (nicht die gerade gewählte ComboBox-Auswahl);
    /// nach dem erfolgreichen Speichern eines Pluginwechsels aktualisiert sie sich auf die neue
    /// wirksame Auswahl — nach einem Abbruch oder einer Verweigerung bliebe erkennbar, was gilt.</summary>
    [Fact]
    public async Task EffectiveProcessingModeStatusText_FollowsPersistedSelectionOnLoadAndSuccessfulSave()
    {
        await _settingService.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await _settingService.SetScmOrchestrationPluginIdAsync(AppSettingService.DefaultOrchestrationPluginId, TestContext.Current.CancellationToken);
        var (sut, gate, commitGate) = CreateSwitchCapableSut();
        await ((AsyncRelayCommand)sut.LoadCommand).ExecuteAsync();

        sut.EffectiveProcessingModeStatusText.Should().Contain("Aktuell wirksam (gespeichert)");
        sut.EffectiveProcessingModeStatusText.Should().Contain(OrchestrationPluginDisplayNames.Resolve(AppSettingService.DefaultOrchestrationPluginId),
            "die Statuszeile zeigt den Anzeigenamen des persistierten wirksamen Plugins");

        // Die noch nicht gespeicherte ComboBox-Auswahl darf die Statuszeile niemals verstellen:
        // Sie folgt ausschließlich dem wirksamen persistierten Stand.
        sut.SelectedOrchestrationPlugin = sut.OrchestrationPluginOptions.Single(x => x.PluginId == "devin-acp");
        sut.EffectiveProcessingModeStatusText.Should().Contain(OrchestrationPluginDisplayNames.Resolve(AppSettingService.DefaultOrchestrationPluginId),
            "die ungespeicherte Auswahl verstellt die Statuszeile nicht");

        // Probe und Commit-Tor werden vorab freigegeben: Der Wechsel vollzieht sich zügig,
        // aber vollständig über den produktiven Übergangspfad.
        gate.ReleaseProbe();
        commitGate.Release();
        var saveTask = ((AsyncRelayCommand)sut.SaveCommand).ExecuteAsync();
        await saveTask;

        sut.ErrorMessage.Should().BeNull("der vorbereitete Wechsel gelingt ohne Fehler");
        sut.EffectiveProcessingModeStatusText.Should().Contain(OrchestrationPluginDisplayNames.Devin,
            "nach dem erfolgreichen Speichern zeigt die Statuszeile die neue wirksame Plugin-Auswahl");
        sut.EffectiveProcessingModeStatusText.Should().NotContain(OrchestrationPluginDisplayNames.Resolve(AppSettingService.DefaultOrchestrationPluginId));
    }

    private (SettingsViewModel Sut, ControlledProbeGate Probe, ControlledCommitGate Commit) CreateSwitchCapableSut()
    {
        var gate = new ControlledProbeGate();
        var commitGate = new ControlledCommitGate();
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
        // Der Override-Pfad der reinen Pfadänderung prüft den noch ungespeicherten Zielpfad über
        // denselben kontrollierten Probedurchlauf — produktiv ist das dieselbe geteilte Probe.
        certification.As<IOrchestrationPluginCertificationDevinOverride>()
            .Setup(x => x.ValidateDevinWithExecutableOverrideAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((_, ct) => gate.RunProbeAsync(ct));

        // Der Manager läuft ohne aktive Hosts: Die Beendigungsphase ist dann fachlich trivial,
        // aber der vollständige Übergangspfad (Sperrung, Zustandsmaschine, atomares Schreiben,
        // zweistufiger Wiederanstoß) bleibt der produktive. Der Commit-Rescan wird über den
        // internen Testeingriffspunkt kontrolliert angehalten; Scope-Auflösung und
        // Einstellungslesen greifen auf dieselbe InMemory-Datenbank wie der übrige Test zu.
        var scopeMock = new Mock<IServiceScope>();
        var scopeFactoryMock = new Mock<IServiceScopeFactory>();
        var serviceProviderMock = new Mock<IServiceProvider>();
        scopeFactoryMock.Setup(f => f.CreateScope()).Returns(scopeMock.Object);
        scopeMock.Setup(s => s.ServiceProvider).Returns(serviceProviderMock.Object);
        serviceProviderMock.Setup(p => p.GetService(typeof(AppSettingService))).Returns(_settingService);
        serviceProviderMock.Setup(p => p.GetService(typeof(Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext))).Returns(_db);
        var sessionManager = new ProjectOrchestrationSessionManager(
            scopeFactoryMock.Object,
            Mock.Of<IOrchestrationMcpServer>(),
            Mock.Of<IOrchestrationAgentBackendFactory>(),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "sws-vm-switchtest-" + Guid.NewGuid().ToString("N")));
        _disposables.Add(sessionManager);
        sessionManager.PendingWorkRescanFailureHook = (_, _) => commitGate.EnterAndWaitAsync();

        var modeService = new ScmProcessingModeService(
            _db,
            _settingService,
            admin.Object,
            certification.Object,
            sessionManager,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe(),
            _credentialStore);
        var sut = new SettingsViewModel(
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
            processingModeService: modeService,
            orchestrationPromptService: new OrchestrationPromptService(_db, NullLogger<OrchestrationPromptService>.Instance),
            orchestrationPluginCertificationService: certification.Object);
        return (sut, gate, commitGate);
    }
}
