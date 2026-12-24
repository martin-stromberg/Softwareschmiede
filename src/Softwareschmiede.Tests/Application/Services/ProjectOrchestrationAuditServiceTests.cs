using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests des projektbezogenen Audit-Schemas: Pflichtfelder (insbesondere die normalisierte
/// Repository-Korrelation), Kennungsgrenzen sowie projekt- und batchbezogene Abfragen.</summary>
public sealed class ProjectOrchestrationAuditServiceTests
{
    private static async Task<Guid> AddProjectAsync(Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext db)
    {
        var project = new Project { Id = Guid.NewGuid(), Name = "Auditprojekt", CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return project.Id;
    }

    private static ProjectOrchestrationAuditEntry CreateEntry(Guid projectId)
        => new()
        {
            ProjectId = projectId,
            CanonicalRepositoryAddress = "github|github.com/owner/repo",
            RepositoryNodeId = "R_kgDOA",
            SessionId = "session-1",
            CliRunId = "run-1",
            BatchId = Guid.NewGuid(),
            ToolName = "create_work_item",
            RequestId = "req-1",
            RedactedParameters = "{\"issueNumber\":7}",
            Outcome = "Success",
            CorrelationId = Guid.NewGuid().ToString("N"),
            TimestampUtc = DateTimeOffset.UtcNow,
        };

    /// <summary>Ein vollständiger Audit-Eintrag wird persistiert und projektbezogen abfragbar.</summary>
    [Fact]
    public async Task RecordAsync_PersistsEntry_QueryableByProjectAndBatch()
    {
        await using var db = TestDbContextFactory.Create();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationAuditService(db, NullLogger<ProjectOrchestrationAuditService>.Instance);
        var entry = CreateEntry(projectId);

        await sut.RecordAsync(entry, TestContext.Current.CancellationToken);

        var byProject = await sut.ListByProjectAsync(projectId, ct: TestContext.Current.CancellationToken);
        byProject.Should().HaveCount(1);
        byProject[0].CanonicalRepositoryAddress.Should().Be("github|github.com/owner/repo");
        byProject[0].ToolName.Should().Be("create_work_item");
        byProject[0].RedactedParameters.Should().Be("{\"issueNumber\":7}");
        var byBatch = await sut.ListByBatchAsync(entry.BatchId!.Value, TestContext.Current.CancellationToken);
        byBatch.Should().HaveCount(1);
    }

    /// <summary>Die normalisierte Repository-Korrelation ist Pflichtfeld.</summary>
    [Fact]
    public async Task RecordAsync_RejectsMissingRepositoryCorrelation()
    {
        await using var db = TestDbContextFactory.Create();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationAuditService(db, NullLogger<ProjectOrchestrationAuditService>.Instance);
        var entry = CreateEntry(projectId);
        entry.CanonicalRepositoryAddress = string.Empty;

        var act = () => sut.RecordAsync(entry, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>ProjectId, Werkzeugname, Ergebnis und Korrelations-ID sind Pflichtfelder.</summary>
    [Theory]
    [InlineData("ProjectId")]
    [InlineData("ToolName")]
    [InlineData("Outcome")]
    [InlineData("CorrelationId")]
    public async Task RecordAsync_RejectsMissingRequiredFields(string field)
    {
        await using var db = TestDbContextFactory.Create();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationAuditService(db, NullLogger<ProjectOrchestrationAuditService>.Instance);
        var entry = CreateEntry(projectId);
        switch (field)
        {
            case "ProjectId": entry.ProjectId = Guid.Empty; break;
            case "ToolName": entry.ToolName = string.Empty; break;
            case "Outcome": entry.Outcome = string.Empty; break;
            case "CorrelationId": entry.CorrelationId = string.Empty; break;
        }

        var act = () => sut.RecordAsync(entry, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>Kennungen über 128 Zeichen werden abgelehnt, nicht trunkiert.</summary>
    [Fact]
    public async Task RecordAsync_RejectsOverlongIdentifiers()
    {
        await using var db = TestDbContextFactory.Create();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationAuditService(db, NullLogger<ProjectOrchestrationAuditService>.Instance);
        var entry = CreateEntry(projectId);
        entry.RequestId = new string('r', 129);

        var act = () => sut.RecordAsync(entry, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>Die Projektbindung ist FK-gesichert: Einträge eines anderen Projekts erscheinen nicht.</summary>
    [Fact]
    public async Task ListByProject_IsScopedToTheProject()
    {
        await using var db = TestDbContextFactory.Create();
        var firstProject = await AddProjectAsync(db);
        var secondProject = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationAuditService(db, NullLogger<ProjectOrchestrationAuditService>.Instance);
        await sut.RecordAsync(CreateEntry(firstProject), TestContext.Current.CancellationToken);

        (await sut.ListByProjectAsync(secondProject, ct: TestContext.Current.CancellationToken)).Should().BeEmpty();
        (await sut.ListByProjectAsync(firstProject, ct: TestContext.Current.CancellationToken)).Should().HaveCount(1);
    }
}
