using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.TestSupport;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Integrationstests der Aufnahme serverseitiger Arbeitsaufträge in denselben generischen Ereigniskern.</summary>
public sealed class ScmWorkOrderEventIngestionServiceTests
{
    /// <summary>Eine gültige generische Beobachtung wird auf die lokale Viewer-Sicht rebasiert, über den Resolver zugeordnet und als normales Kernereignis aufgenommen.</summary>
    [Fact]
    public async Task IngestAsync_ShouldRebaseViewerAndCreateCoreEvent_ForLocalRepository()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        await AddLocalRepositoryAsync(db, fixture);
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Kind.Should().Be(ScmWorkOrderIngestionKind.Offered);
        result.EventId.Should().NotBeNull();
        var item = await db.ScmIncomingEvents.SingleAsync(x => x.EventKey == order.Event.EventKey, TestContext.Current.CancellationToken);
        item.Id.Should().Be(result.EventId!.Value);
        var stored = ScmEventStore.Observation(item);
        stored.EventKey.Should().Be(order.Event.EventKey);
        stored.Reference.Repository.ViewerLogin.Should().Be(fixture.Repository.ViewerLogin);
        stored.Reference.Repository.ViewerId.Should().Be(fixture.Repository.ViewerId);
        stored.Reference.Repository.RepositoryId.Should().Be(order.Event.Reference.Repository.RepositoryId);
        (await db.ScmObservationCheckpoints.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        (await db.WorkItems.CountAsync(x => x.IssueReference != null && x.IssueReference.IssueNumber == 7, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    /// <summary>Die bestehende Trigger-Validierung bleibt führend: Ohne Trigger entsteht weder Aufgabe noch Parallelverarbeitung.</summary>
    [Fact]
    public async Task IngestAsync_ShouldNotCreateTaskOrEvent_WhenTriggerIsMissing()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        await AddLocalRepositoryAsync(db, fixture);
        var order = CreateOrder(fixture, "nur ein kommentar ohne auslöser");
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Kind.Should().Be(ScmWorkOrderIngestionKind.Offered);
        result.EventId.Should().BeNull();
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        (await db.WorkItems.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        fixture.Git.As<IScmEventSource>().Verify(x => x.ReadIssueAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Ein bereits im Kern bekannter EventKey wird ohne erneute Referenzauflösung dedupliziert;
    /// dadurch bleibt ein erfolgreich aufgenommener Auftrag auch bei späteren Providerstörungen erfolgreich.</summary>
    [Fact]
    public async Task IngestAsync_ShouldDeduplicateExistingCoreEvent_WithoutResolvingAgain()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        await AddLocalRepositoryAsync(db, fixture);
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();
        var first = await sut.IngestAsync(order, TestContext.Current.CancellationToken);
        fixture.Git.As<IScmEventSource>().Setup(x => x.ReadIssueAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Providerstörung nach der ersten Aufnahme"));

        var second = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        second.Kind.Should().Be(ScmWorkOrderIngestionKind.Offered);
        second.EventId.Should().Be(first.EventId);
        second.ProcessingError.Should().BeNull();
        (await db.ScmIncomingEvents.CountAsync(x => x.EventKey == order.Event.EventKey, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    /// <summary>Ein auslösender Auftrag ohne auflösbare Aufgabe ist keine erfolgreiche Filterung:
    /// die Aufnahme bleibt im Kern sichtbar verworfen, zugleich erhält der Hintergrunddienst eine Failed-Diagnose.</summary>
    [Fact]
    public async Task IngestAsync_ShouldReportProcessingError_WhenTriggeredTaskCannotBeResolved()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        await AddLocalRepositoryAsync(db, fixture);
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Kind.Should().Be(ScmWorkOrderIngestionKind.Offered);
        result.EventId.Should().BeNull();
        result.ProcessingError.Should().Be(ScmEventStore.UnassignedDiagnostic);
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        (await db.ScmContentSnapshots.CountAsync(x => x.ContentKey == order.Event.ContentKey, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    /// <summary>Im separaten Kontomodus bleibt die bestehende frei stehende Bot-Erwähnung der Auslöser;
    /// die Push-Aufnahme führt kein eigenes Trigger-Modell ein.</summary>
    [Fact]
    public async Task IngestAsync_ShouldAcceptFreeStandingBotMention_InSeparateAccountMode()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        fixture.Git.As<IScmEventSource>().Setup(x => x.GetEventRepositoryAsync(It.IsAny<ScmRepositoryContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ScmRepositoryContext context, CancellationToken _) => context.Account == ScmAccountMode.SeparateAccount
                ? ScmDispatchFixture.BotRepository
                : fixture.Repository);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        await AddLocalRepositoryAsync(db, fixture);
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        await settings.SetScmAccountModeAsync(ScmAccountMode.SeparateAccount, TestContext.Current.CancellationToken);
        var order = CreateOrder(fixture, "@scm-bot bitte übernehmen");
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Kind.Should().Be(ScmWorkOrderIngestionKind.Offered);
        result.EventId.Should().NotBeNull();
        var item = await db.ScmIncomingEvents.SingleAsync(x => x.EventKey == order.Event.EventKey, TestContext.Current.CancellationToken);
        ScmEventStore.Observation(item).Reference.Repository.Account.Should().Be(ScmAccountMode.SeparateAccount);
    }

    /// <summary>Gleicher owner/name reicht nicht: Die stabile Repository-Node-ID des Auftrags muss
    /// zur lokal aufgelösten Repository-Identität passen, damit ein wiederverwendeter Name kein fremdes Ereignis übernimmt.</summary>
    [Fact]
    public async Task IngestAsync_ShouldReturnNotApplicable_WhenRepositoryNodeIdDiffers()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        await AddLocalRepositoryAsync(db, fixture);
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen", repositoryId: "R_other");
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Should().Be(ScmWorkOrderIngestionResult.NotApplicable);
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Ein Auftrag eines lokal unbekannten Repositorys wird nicht als Fehler dieser Instanz behandelt, sondern zur Freigabe markiert.</summary>
    [Fact]
    public async Task IngestAsync_ShouldReturnNotApplicable_ForUnknownLocalRepository()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using var scope = fixture.Services.CreateScope();
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Should().Be(ScmWorkOrderIngestionResult.NotApplicable);
    }

    /// <summary>Erweiterte und künftig unbekannte Ereignisarten werden ohne Providerzugriff
    /// oder Fehler als nicht zuständig freigegeben; der klassische Kern bleibt unverändert.</summary>
    [Theory]
    [InlineData("workflow_run.completed")]
    [InlineData("dependabot_alert.created")]
    [InlineData("future_provider_event.unknown")]
    public async Task IngestAsync_ShouldReleaseNonLegacyEventTypesWithoutError(string eventType)
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen") with { EventType = eventType };
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Should().Be(ScmWorkOrderIngestionResult.NotApplicable);
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        fixture.Git.As<IScmEventSource>().Verify(x => x.GetEventRepositoryAsync(It.IsAny<ScmRepositoryContext>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Keine stille candidates[0]-Willkür: Bei einer Mehrfachzuordnung desselben Repositorys
    /// endet die Aufnahme mit einer verständlichen Failed-Konfliktdiagnose statt mit der Willkür des
    /// ersten Kandidaten.</summary>
    [Fact]
    public async Task IngestAsync_ShouldFailWithConflictDiagnosis_WhenRepositoryIsAssignedToMultipleProjects()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        await AddLocalRepositoryAsync(db, fixture);
        await AddSecondLocalRepositoryAsync(db, fixture);
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.EventId.Should().BeNull("ein nicht eindeutig zugeordnetes Repository nimmt nicht an der Verarbeitung teil");
        result.ProcessingError.Should().NotBeNullOrEmpty("die Konfliktdiagnose ist die Failed-Begründung");
        result.ProcessingError.Should().Contain("Mehrfachzuordnung");
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Ein einzelner, aber konfliktmarkierter Kandidat (Altbestand) wird ebenfalls als
    /// nicht eindeutig zugeordnet behandelt.</summary>
    [Fact]
    public async Task IngestAsync_ShouldFailWithConflictDiagnosis_WhenCandidateIsConflictFlagged()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        await AddLocalRepositoryAsync(db, fixture);
        var flagged = await db.GitRepositories.SingleAsync(TestContext.Current.CancellationToken);
        flagged.UniquenessConflict = true;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        var sut = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.EventId.Should().BeNull();
        result.ProcessingError.Should().Contain("nicht eindeutig zugeordnet");
    }

    private static async Task AddSecondLocalRepositoryAsync(SoftwareschmiedeDbContext db, ScmDispatchFixture fixture)
    {
        var project = new Project { Id = Guid.NewGuid(), Name = "Zweitprojekt" };
        var repository = new GitRepository
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            RepositoryUrl = "owner/repo",
            RepositoryName = "repo",
            PluginType = fixture.Repository.ProviderPrefix,
            Active = true,
            UniquenessConflict = true,
        };
        db.AddRange(project, repository);
        var first = await db.GitRepositories.FirstAsync(TestContext.Current.CancellationToken);
        first.UniquenessConflict = true;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task AddLocalRepositoryAsync(SoftwareschmiedeDbContext db, ScmDispatchFixture fixture)
    {
        var project = new Project { Id = Guid.NewGuid(), Name = "SCM" };
        var repository = new GitRepository
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            // Die Mock-Quelle implementiert keinen Alias-Normalisierer; owner/name ist daher
            // hier der kanonische Roh-Alias. Produktiv normalisiert das SCM-Plugin HTTPS/SSH-Formen.
            RepositoryUrl = "owner/repo",
            RepositoryName = "repo",
            PluginType = fixture.Repository.ProviderPrefix,
            Active = true,
        };
        db.AddRange(project, repository);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static ScmWorkOrderDto CreateOrder(ScmDispatchFixture fixture, string body, string? repositoryId = null)
    {
        var serverRepository = fixture.Repository with
        {
            RepositoryId = repositoryId ?? fixture.Repository.RepositoryId,
            ViewerId = "installation-1",
            ViewerLogin = "github-app",
            CanWrite = false,
        };
        var now = DateTimeOffset.UtcNow;
        var observation = new ScmEventObservation(new ScmEventReference(serverRepository, ScmReferenceKind.Issue, 7),
            ScmContentKind.Description, "I_7", null, now, now, null, "U_1", "owner", null, null,
            body, "https://github.com/owner/repo/issues/7", now);
        return new ScmWorkOrderDto(Guid.NewGuid(), serverRepository.ProviderPrefix, "installation", "issues.opened",
            "Issue", 7, "I_7", observation.Url, now, 0, now, null, observation);
    }
}
