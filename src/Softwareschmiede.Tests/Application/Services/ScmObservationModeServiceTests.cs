using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der Wirksamkeitsprüfung des Beobachtungsmodus (<see cref="ScmObservationModeService"/>):
/// Der Inbox-/Pull-Abruf wird nur für GitHub und nur bei gewähltem GitHub-App-Modus mit über den
/// Status-Endpunkt bestätigt vollständiger Einrichtung abgeschaltet; jeder unklare Zustand lässt
/// den Abruf konservativ aktiv.</summary>
public sealed class ScmObservationModeServiceTests : IDisposable
{
    private const string GitHub = ScmObservationModeService.GitHubPluginPrefix;

    private readonly SoftwareschmiedeDbContext _db = TestDbContextFactory.Create();
    private readonly AppSettingService _settings;

    /// <inheritdoc cref="ScmObservationModeServiceTests"/>
    public ScmObservationModeServiceTests()
        => _settings = new AppSettingService(_db, NullLogger<AppSettingService>.Instance);

    /// <summary>Räumt den InMemory-Datenbankkontext auf.</summary>
    public void Dispose() => _db.Dispose();

    /// <summary>Standard (kein gespeicherter Modus): Der Abruf wird nie ersetzt.</summary>
    [Fact]
    public async Task IsInboxPullReplacedAsync_DefaultMode_NeverReplaces()
    {
        var sut = CreateSut(CompleteStatus());

        (await sut.IsInboxPullReplacedAsync(GitHub, TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    /// <summary>GitHub-App-Modus mit bestätigt vollständiger Einrichtung ersetzt den GitHub-Abruf.</summary>
    [Fact]
    public async Task IsInboxPullReplacedAsync_GitHubAppModeWithConfirmedSetup_ReplacesGitHub()
    {
        await _settings.SetScmObservationModeAsync(ScmObservationMode.GitHubApp, TestContext.Current.CancellationToken);
        var sut = CreateSut(CompleteStatus());

        (await sut.IsInboxPullReplacedAsync(GitHub, TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    /// <summary>Der Präfix-Vergleich ist groß-/kleinschreibungsunabhängig wie die übrigen Plugin-Vergleiche.</summary>
    [Fact]
    public async Task IsInboxPullReplacedAsync_PrefixCasing_IsIgnored()
    {
        await _settings.SetScmObservationModeAsync(ScmObservationMode.GitHubApp, TestContext.Current.CancellationToken);
        var sut = CreateSut(CompleteStatus());

        (await sut.IsInboxPullReplacedAsync("softwareschmiede.github", TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    /// <summary>Andere Provider (z. B. BitBucket) werden vom GitHub-App-Modus niemals erfasst.</summary>
    [Fact]
    public async Task IsInboxPullReplacedAsync_OtherProvider_NeverReplaces()
    {
        await _settings.SetScmObservationModeAsync(ScmObservationMode.GitHubApp, TestContext.Current.CancellationToken);
        var sut = CreateSut(CompleteStatus());

        (await sut.IsInboxPullReplacedAsync("Softwareschmiede.BitBucket", TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    /// <summary>Explizit gewählter Inbox-Modus bleibt auch bei bestätigter Einrichtung aktiv.</summary>
    [Fact]
    public async Task IsInboxPullReplacedAsync_InboxPullMode_NeverReplaces()
    {
        await _settings.SetScmObservationModeAsync(ScmObservationMode.InboxPull, TestContext.Current.CancellationToken);
        var sut = CreateSut(CompleteStatus());

        (await sut.IsInboxPullReplacedAsync(GitHub, TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    /// <summary>Unvollständige Einrichtung: Der Abruf bleibt aktiv (Akzeptanzkriterium 3).</summary>
    [Fact]
    public async Task IsInboxPullReplacedAsync_IncompleteSetup_KeepsPullActive()
    {
        await _settings.SetScmObservationModeAsync(ScmObservationMode.GitHubApp, TestContext.Current.CancellationToken);
        var sut = CreateSut(new GitHubAppAdminConnectionsStatus(1, 0, 1, false, []));

        (await sut.IsInboxPullReplacedAsync(GitHub, TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    /// <summary>Noch keine Anbindung auf dem Server: Der Abruf bleibt aktiv.</summary>
    [Fact]
    public async Task IsInboxPullReplacedAsync_NoConnection_KeepsPullActive()
    {
        await _settings.SetScmObservationModeAsync(ScmObservationMode.GitHubApp, TestContext.Current.CancellationToken);
        var sut = CreateSut(new GitHubAppAdminConnectionsStatus(0, 0, 0, false, []));

        (await sut.IsInboxPullReplacedAsync(GitHub, TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    /// <summary>Server nicht erreichbar (z. B. Serverausfall): Der Abruf reaktiviert sich
    /// konservativ von selbst, damit im neuen Modus keine Ereignisse verloren gehen.</summary>
    [Fact]
    public async Task IsInboxPullReplacedAsync_StatusNotQueryable_KeepsPullActive()
    {
        await _settings.SetScmObservationModeAsync(ScmObservationMode.GitHubApp, TestContext.Current.CancellationToken);
        var sut = CreateSut(null);

        (await sut.IsInboxPullReplacedAsync(GitHub, TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    private ScmObservationModeService CreateSut(GitHubAppAdminConnectionsStatus? status)
        => new(_settings, new FakeGitHubAppAdminService(status), NullLogger<ScmObservationModeService>.Instance);

    private static GitHubAppAdminConnectionsStatus CompleteStatus()
        => new(1, 1, 0, true, []);

    /// <summary>Testdouble des Admin-Fachdienstes: liefert den vorgegebenen Einrichtungsstatus
    /// oder einen Serverfehler (<see langword="null"/>), ohne HTTP.</summary>
    private sealed class FakeGitHubAppAdminService(GitHubAppAdminConnectionsStatus? status) : IGitHubAppAdminService
    {
        public Task<GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>> GetStatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(status is not null
                ? GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(status)
                : GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(
                    GitHubAppAdminErrorKind.ServerUnavailable, "Der Status-Server ist nicht erreichbar."));

        public Task<GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>> GetMigrationDiagnosticsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Error(
                GitHubAppAdminErrorKind.ServerUnavailable, "Der Status-Server ist nicht erreichbar."));

        public Task<GitHubAppAdminResult<GitHubAppAdminSavedConnection>> SaveConnectionAsync(
            GitHubAppAdminConnectionInput input, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
