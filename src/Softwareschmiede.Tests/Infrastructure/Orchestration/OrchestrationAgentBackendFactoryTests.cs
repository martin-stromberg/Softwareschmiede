using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Vertragstests der auswahlauflösenden Orchestrierungs-Backend-Factory: benannte
/// Copilot-/Devin-Auflösung nach der jeweils persistierten Plugin-ID, Copilot-Default bei
/// fehlender Auswahl, erneutes Lesen je Sessionstart (kein einmaliger Singleton-Entscheid)
/// und fail-closed Ablehnung unbekannter IDs ohne stillen Fallback.</summary>
public sealed class OrchestrationAgentBackendFactoryTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-backendfactory-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly ServiceProvider _provider;
    private readonly IOrchestrationAgentBackend _copilot = new FakeOrchestrationAgentBackend(new FakeOrchestrationAgentBackend.PersistedStore(), pluginId: "github-copilot-cli");
    private readonly IOrchestrationAgentBackend _devin = new FakeOrchestrationAgentBackend(new FakeOrchestrationAgentBackend.PersistedStore(), pluginId: "devin-acp");

    /// <summary>Erstellt die Testumgebung mit temporärer SQLite-Datenbank.</summary>
    public OrchestrationAgentBackendFactoryTests()
    {
        var services = new ServiceCollection();
        services.AddDbContext<SoftwareschmiedeDbContext>(o => o.UseSqlite($"Data Source={_databasePath}"));
        services.AddLogging();
        services.AddScoped<AppSettingService>();
        _provider = services.BuildServiceProvider();
        using var scope = _provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>().Database.Migrate();
    }

    /// <summary>Entsorgt die Testumgebung und entfernt die SQLite-Testdatenbank.</summary>
    public void Dispose()
    {
        _provider.Dispose();
        try { if (File.Exists(_databasePath)) File.Delete(_databasePath); } catch (IOException) { }
    }

    private OrchestrationAgentBackendFactory CreateFactory()
        => new(
            _provider.GetRequiredService<IServiceScopeFactory>(),
            [_copilot, _devin],
            NullLogger<OrchestrationAgentBackendFactory>.Instance);

    private async Task SetSelectionAsync(string pluginId)
    {
        using var scope = _provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppSettingService>().SetScmOrchestrationPluginIdAsync(pluginId);
    }

    /// <summary>Ohne persistierte Auswahl liefert die Factory den Copilot-Default.</summary>
    [Fact]
    public async Task BackendFactory_ResolvesCopilot_WhenNoSelectionPersisted()
    {
        var backend = await CreateFactory().CreateForCurrentSelectionAsync(TestContext.Current.CancellationToken);
        backend.PluginId.Should().Be("github-copilot-cli");
    }

    /// <summary>Die benannte Auflösung liefert Copilot und Devin passend zur persistierten ID
    /// und liest die Auswahl je Aufruf erneut — ein Wechsel wirkt ohne Neuerzeugung der Factory.</summary>
    [Fact]
    public async Task BackendFactory_ResolvesNamedBackend_PerSelectionAtEveryCall()
    {
        var factory = CreateFactory();
        await SetSelectionAsync("devin-acp");
        (await factory.CreateForCurrentSelectionAsync(TestContext.Current.CancellationToken)).PluginId.Should().Be("devin-acp");

        await SetSelectionAsync("github-copilot-cli");
        (await factory.CreateForCurrentSelectionAsync(TestContext.Current.CancellationToken)).PluginId.Should().Be("github-copilot-cli",
            "die Auswahl wird je Sessionstart erneut gelesen statt einmalig im Singleton zwischenzuhalten");
    }

    /// <summary>Eine unbekannte persistierte Plugin-ID wird fail-closed abgelehnt statt still
    /// auf Copilot oder ein anderes Backend zu fallen.</summary>
    [Fact]
    public async Task BackendFactory_ThrowsFailClosed_WhenPluginIdUnknown()
    {
        await SetSelectionAsync("unbekanntes-plugin");
        var factory = CreateFactory();
        var act = () => factory.CreateForCurrentSelectionAsync(TestContext.Current.CancellationToken);
        var exception = await act.Should().ThrowAsync<InvalidOperationException>();
        exception.Which.Message.Should().Contain("unbekanntes-plugin");
        exception.Which.Message.Should().Contain("unbekannt", "die Ablehnung benennt den fail-closed Grund verständlich");
    }

    /// <summary>Die Recording-Testfactory bildet die angeforderte Plugin-ID als ehrlichen
    /// Kontext im Backend ab und teilt sich den Dateizugriff über Instanzen hinweg.</summary>
    [Fact]
    public async Task BackendFactory_RecordingTestMode_CarriesRequestedPluginContext()
    {
        var recordingPath = Path.Combine(Path.GetTempPath(), "sws-recording-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            var factory = new RecordingOrchestrationAgentBackendFactory(
                _provider.GetRequiredService<IServiceScopeFactory>(),
                recordingPath);
            await SetSelectionAsync("devin-acp");
            var devinBackend = await factory.CreateForCurrentSelectionAsync(TestContext.Current.CancellationToken);
            devinBackend.PluginId.Should().Be("devin-acp", "die angeforderte Plugin-ID bleibt als Kontext erhalten");

            await SetSelectionAsync("github-copilot-cli");
            var copilotBackend = await factory.CreateForCurrentSelectionAsync(TestContext.Current.CancellationToken);
            copilotBackend.PluginId.Should().Be("github-copilot-cli");

            await using var session = await devinBackend.StartAsync(
                new OrchestrationAgentProcessLaunch(Guid.NewGuid(), "systemprompt", "key-1", Path.GetTempPath()),
                TestContext.Current.CancellationToken);
            var recording = File.ReadAllText(recordingPath);
            recording.Should().Contain("plugin=devin-acp", "das Aufzeichnungsprotokoll führt den Plugin-Kontext");
        }
        finally
        {
            try { if (File.Exists(recordingPath)) File.Delete(recordingPath); } catch (IOException) { }
        }
    }
}
