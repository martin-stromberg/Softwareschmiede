using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Dialogeigenes Laden und Filtern der projektbezogenen Audit-Einsicht über dieselbe
/// kuratierte Datenquelle wie die frühere Inline-Liste.</summary>
public sealed class ProjectOrchestrationAuditDialogViewModelTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), "sws-audit-dialog-" + Guid.NewGuid().ToString("N") + ".db");

    /// <inheritdoc/>
    public void Dispose()
    {
        try
        {
            if (File.Exists(_dbPath))
                File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Der initiale Ladevorgang zeigt die vorhandenen Einträge chronologisch und mit dem
    /// etablierten übersetzten Anzeigemapping.</summary>
    [Fact]
    public async Task AuditDialog_InitialLoad_ShowsChronologicalMappedEntries()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId);

        using var provider = CreateProvider();
        using var sut = CreateViewModel(projectId, provider);
        await sut.QueueLoadForTest();

        sut.ErrorMessage.Should().BeNull();
        sut.AuditItems.Should().HaveCount(3);
        sut.AuditItems.Select(x => x.ToolLabel).Should().ContainInOrder(
            "Ereignis-Absenderprüfung",
            "SCM-Kommentar erstellen",
            "audit-tool-beta");
        sut.AuditItems[0].OutcomeLabel.Should().Be("abgelehnt");
        sut.AuditItems[1].OutcomeLabel.Should().Be("erfolgreich");
        sut.AuditItems[2].ErrorLabel.Should().Contain("E2E-FEHLER");
        sut.HasEntries.Should().BeTrue();
    }

    /// <summary>Die Filtereingabe lädt ohne zusätzliche Anwenden-Schaltfläche erneut und nutzt
    /// die bestehende Datenquellenfilterung inklusive übersetzter Begriffe.</summary>
    [Fact]
    public async Task AuditDialog_FilterTextChange_ReloadsAndFiltersEntries()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId);

        using var provider = CreateProvider();
        using var sut = CreateViewModel(projectId, provider);
        await sut.QueueLoadForTest();

        sut.FilterText = "kommentar";
        await sut.QueueLoadForTest();

        sut.AuditItems.Should().ContainSingle();
        sut.AuditItems[0].ToolLabel.Should().Be("SCM-Kommentar erstellen");
        sut.AuditItems[0].RepositoryAddress.Should().Be("test|e2e/repo");

        sut.FilterText = "absender";
        await sut.QueueLoadForTest();

        sut.AuditItems.Should().ContainSingle();
        sut.AuditItems[0].ToolLabel.Should().Be("Ereignis-Absenderprüfung");
        sut.AuditItems[0].OutcomeLabel.Should().Be("abgelehnt");
    }

    /// <summary>Schnell aufeinanderfolgende Filtereingaben werden seriell nachgezogen; am Ende
    /// gilt die letzte Eingabe statt einer verworfenen Zwischeneingabe.</summary>
    [Fact]
    public async Task AuditDialog_RapidSuccessiveFilterChanges_KeepLatestInput()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId);

        using var provider = CreateProvider();
        using var sut = CreateViewModel(projectId, provider);
        await sut.QueueLoadForTest();

        sut.FilterText = "audit-tool-alpha";
        _ = sut.QueueLoadForTest();
        sut.FilterText = "audit-tool-beta";
        await sut.QueueLoadForTest();

        sut.FilterText.Should().Be("audit-tool-beta");
        sut.AuditItems.Should().ContainSingle();
        sut.AuditItems[0].ToolLabel.Should().Be("audit-tool-beta");
    }

    /// <summary>Ein technischer Ladefehler bleibt verständlich im Dialog sichtbar statt die
    /// Auditfläche lautlos leer wirken zu lassen.</summary>
    [Fact]
    public async Task AuditDialog_LoadFailure_ShowsUnderstandableError()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var sut = CreateViewModel(Guid.NewGuid(), provider);
        await sut.QueueLoadForTest();

        sut.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        sut.ErrorMessage.Should().Contain("Die Audit-Einsicht konnte nicht geladen werden");
    }

    private ProjectOrchestrationAuditDialogViewModel CreateViewModel(Guid projectId, IServiceProvider provider)
        => new(
            projectId,
            "Audit-Testprojekt",
            provider,
            NullLogger<ProjectOrchestrationAuditDialogViewModel>.Instance);

    private ServiceProvider CreateProvider()
    {
        var db = TestDbContextFactory.CreateSqlite($"Data Source={_dbPath}");
        var insight = new ProjectOrchestrationInsightService(db, null!);
        var services = new ServiceCollection();
        services.AddSingleton(insight);
        return services.BuildServiceProvider();
    }

    private async Task SeedAsync(Guid projectId)
    {
        await using var db = TestDbContextFactory.CreateSqlite($"Data Source={_dbPath}");
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        db.Projects.Add(new Project { Id = projectId, Name = "Audit-Testprojekt", CreatedAt = DateTimeOffset.UtcNow });
        db.ProjectOrchestrationAuditEntries.Add(new ProjectOrchestrationAuditEntry
        {
            ProjectId = projectId,
            CanonicalRepositoryAddress = "test|e2e/repo",
            ToolName = "ingestion_sender_policy",
            Outcome = "rejected",
            ErrorCode = "sender-not-allowed",
            CorrelationId = "corr-sender",
            TimestampUtc = DateTimeOffset.UtcNow.AddMinutes(-3),
        });
        db.ProjectOrchestrationAuditEntries.Add(new ProjectOrchestrationAuditEntry
        {
            ProjectId = projectId,
            CanonicalRepositoryAddress = "test|e2e/repo",
            ToolName = "comment_add",
            Outcome = "Success",
            CorrelationId = "corr-comment",
            TimestampUtc = DateTimeOffset.UtcNow.AddMinutes(-2),
        });
        db.ProjectOrchestrationAuditEntries.Add(new ProjectOrchestrationAuditEntry
        {
            ProjectId = projectId,
            CanonicalRepositoryAddress = "test|e2e/repo",
            ToolName = "audit-tool-beta",
            Outcome = "Error",
            ErrorCode = "E2E-FEHLER",
            CorrelationId = "corr-beta",
            TimestampUtc = DateTimeOffset.UtcNow.AddMinutes(-1),
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
