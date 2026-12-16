using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;
using Softwareschmiede.Tests.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests des fail-closed Aktivierungs-Gatings des globalen Verarbeitungsmodus.</summary>
public sealed class ScmProcessingModeServiceTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-mode-" + Guid.NewGuid().ToString("N") + ".db");

    /// <summary>Entfernt die SQLite-Testdatenbank.</summary>
    public void Dispose()
    {
        try { if (File.Exists(_databasePath)) File.Delete(_databasePath); }
        catch (IOException) { }
    }

    private SoftwareschmiedeDbContext CreateContext()
    {
        var db = TestDbContextFactory.CreateSqlite($"Data Source={_databasePath}");
        db.Database.Migrate();
        return db;
    }

    private static ScmProcessingModeService CreateSut(
        SoftwareschmiedeDbContext db,
        IGitHubAppAdminService admin,
        IOrchestrationPluginCertificationService certification)
        => new(
            db,
            new AppSettingService(db, NullLogger<AppSettingService>.Instance),
            admin,
            certification,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock());

    private static GitHubAppAdminConnectionsStatus CompleteStatus()
        => new(1, 1, 0, true,
        [
            new GitHubAppAdminConnectionSummary(Guid.NewGuid(), "app", 12, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true),
        ]);

    private static GitHubAppAdminMigrationDiagnostics SuccessfulMigration(bool canDeliver = true, string[]? missing = null)
        => new(
        [
            new GitHubAppAdminConnectionMigrationDiagnostics(
                Guid.NewGuid(), "app", 12, true, "app", null, false,
                [new GitHubAppAdminMigrationEventTypeState("issues", canDeliver, true, true, canDeliver, missing ?? [])]),
        ], []);

    /// <summary>Die SQLite-Migration erzeugt die neue Watermark-Tabelle und Projektspalte und
    /// versieht Bestandsinstallationen explizit mit dem klassischen Modus.</summary>
    [Fact]
    public async Task Migration_ShouldCreateProcessingModeSchema_AndClassicDefaultSetting()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);

        (await settings.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring,
                "die Migration schreibt den produktiven Modus explizit, damit kein interner Altschalter später führend wird");
        (await db.ProjectOrchestrationStreamWatermarks.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        var project = new Project { Id = Guid.NewGuid(), Name = "Migration", CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        project.OrchestrationTransitionState.Should().Be(ProjectOrchestrationTransitionState.None);
    }

    /// <summary>Das Gating sammelt alle Verweigerungsgründe statt nach dem ersten abzubrechen:
    /// unvollständige App, fehlende Migration, Repository-Konflikt und unzertifiziertes Plugin
    /// erscheinen gemeinsam in der verständlichen Rückmeldung.</summary>
    [Fact]
    public async Task ValidateSmartActivation_CollectsAllRefusalReasons()
    {
        using var db = CreateContext();
        var project = new Project { Id = Guid.NewGuid(), Name = "p", CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        db.GitRepositories.Add(new GitRepository
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            PluginType = "github",
            RepositoryUrl = "owner/repo",
            RepositoryName = "repo",
            Active = true,
            UniquenessConflict = true,
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 0, 1, false, [])));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(new GitHubAppAdminMigrationDiagnostics(
            [
                new GitHubAppAdminConnectionMigrationDiagnostics(Guid.NewGuid(), "app", 12, true, "app", null, true,
                    [new GitHubAppAdminMigrationEventTypeState("issues", false, false, false, false, ["Berechtigung issues", "Webhook issues"])]),
            ], [])));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Plugin nicht zertifiziert"));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var result = await sut.ValidateSmartActivationAsync("unknown", TestContext.Current.CancellationToken);

        result.Allowed.Should().BeFalse();
        result.Reasons.Should().HaveCountGreaterThanOrEqualTo(4, "alle zutreffenden Gründe müssen gleichzeitig angezeigt werden");
        result.Reasons.Should().Contain(x => x.Contains("nicht vollständig eingerichtet"));
        result.Reasons.Should().Contain(x => x.Contains("noch nicht für alle erweiterten Ereignisse migriert"));
        result.Reasons.Should().Contain(x => x.Contains("Repository-Mehrfachzuordnungen"));
        result.Reasons.Should().Contain("Plugin nicht zertifiziert");
    }

    /// <summary>Plugin-/Zertifizierungsfehler werden an der Gate-Grenze zentral redigiert, bevor sie in UI- oder Reporttexte gelangen.</summary>
    [Fact]
    public async Task ValidateSmartActivation_RedactsSecretMaterialInCertificationRefusalReason()
    {
        using var db = CreateContext();
        const string bearer = "gate-bearer-token-12345678901234567890";
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Zertifizierung fehlgeschlagen: Bearer " + bearer + " password=gate-password-secret"));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var result = await sut.ValidateSmartActivationAsync("unknown", TestContext.Current.CancellationToken);

        result.Allowed.Should().BeFalse();
        result.Reasons.Should().NotBeEmpty();
        result.Reasons.Should().NotContain(x => x.Contains(bearer, StringComparison.Ordinal));
        result.Reasons.Should().NotContain(x => x.Contains("gate-password-secret", StringComparison.Ordinal));
        result.Reasons.Should().Contain(x => x.Contains("[redacted-secret]", StringComparison.Ordinal));
    }

    /// <summary>Ein lediglich noch nicht beobachtetes CanDeliver ist kein Verweigerungsgrund,
    /// wenn Berechtigung und Webhook vollständig registriert sind. Erst dann ist das Gating bei
    /// vollständiger App, sauberer Migration, konfliktfreien Repositories und zertifizierter CLI erfolgreich.</summary>
    [Fact]
    public async Task ValidateSmartActivation_AllowsUnobservedDelivery_WhenNoRequirementsMissing()
    {
        using var db = CreateContext();
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration(canDeliver: false)));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var result = await sut.ValidateSmartActivationAsync(AppSettingService.DefaultOrchestrationPluginId, TestContext.Current.CancellationToken);

        result.Allowed.Should().BeTrue(string.Join(" | ", result.Reasons));
        result.Reasons.Should().BeEmpty();
    }

    /// <summary>Der Happy Path der smarten Aktivierung persistiert Modus und zertifizierte
    /// Plugin-ID erst nach dem vollständig erfolgreichen Gating.</summary>
    [Fact]
    public async Task ChangeMode_ClassicToSmart_PersistsModeAndPlugin_AfterSuccessfulGate()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var result = await sut.ChangeModeAsync(ScmProcessingMode.SmartOrchestration,
            AppSettingService.DefaultOrchestrationPluginId, TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Reasons));
        result.PreviousMode.Should().Be(ScmProcessingMode.ClassicMonitoring);
        result.EffectiveMode.Should().Be(ScmProcessingMode.SmartOrchestration);
        result.ControlledCompletionStarted.Should().BeFalse();
        (await settings.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.SmartOrchestration);
        (await settings.GetScmOrchestrationPluginIdAsync(TestContext.Current.CancellationToken))
            .Should().Be(AppSettingService.DefaultOrchestrationPluginId);
        (await settings.GetScmClassicResumeWatermarkUtcAsync(TestContext.Current.CancellationToken))
            .Should().BeNull("der Resume-Watermark entsteht ausschließlich beim Rückwechsel in die klassische Überwachung");
    }

    /// <summary>Der Rückwechsel smart→klassisch persistiert Modus und Resume-Watermark gemeinsam
    /// und leitet erst danach den kontrollierten Orchestrierungsabschluss ein. Der Watermark liegt
    /// am Übergangszeitpunkt, damit klassische Quellen nicht in die Vollhistorie zurückfallen.</summary>
    [Fact]
    public async Task ChangeMode_SmartToClassic_PersistsResumeWatermarkAndStartsControlledCompletion()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        var turnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.PromptHandler = async context =>
        {
            if (context.Prompt.Contains("ev-moduswechsel", StringComparison.Ordinal))
                await turnGate.Task;
        };
        await harness.IngestEventAsync("ev-moduswechsel");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(x => x.Prompt.Contains("ev-moduswechsel", StringComparison.Ordinal)),
            "Beginn des noch offenen Orchestrierungs-Turns");
        using var scope = harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        var admin = new Mock<IGitHubAppAdminService>();
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        var sut = new ScmProcessingModeService(
            db,
            settings,
            admin.Object,
            certification.Object,
            harness.Manager,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock());

        var beforeUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var result = await sut.ChangeModeAsync(ScmProcessingMode.ClassicMonitoring,
            AppSettingService.DefaultOrchestrationPluginId, TestContext.Current.CancellationToken);
        var afterUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Reasons));
        result.PreviousMode.Should().Be(ScmProcessingMode.SmartOrchestration);
        result.EffectiveMode.Should().Be(ScmProcessingMode.ClassicMonitoring);
        result.ControlledCompletionStarted.Should().BeTrue();
        (await settings.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring);
        var watermarkUtcMs = await settings.GetScmClassicResumeWatermarkUtcAsync(TestContext.Current.CancellationToken);
        watermarkUtcMs.Should().NotBeNull("klassische timestamp-/pull-basierte Quellen benötigen die explizite Untergrenze");
        watermarkUtcMs!.Value.Should().BeInRange(beforeUtcMs, afterUtcMs);
        var transition = await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
            .GetTransitionStateAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        turnGate.TrySetResult();
        transition.Should().Be(ProjectOrchestrationTransitionState.Completing,
            "der kontrollierte Abschluss wird persistent sichtbar eingeleitet, solange noch zugestellte Verarbeitung offen ist");
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var verifyScope = harness.Provider.CreateScope();
                return await verifyScope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                    .GetTransitionStateAsync(harness.ProjectId, TestContext.Current.CancellationToken) == ProjectOrchestrationTransitionState.None;
            },
            "kontrolliertes Ende nach dem Ende des offenen Turns");
    }
}
