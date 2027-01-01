using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Exceptions;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der Repository-Eindeutigkeit über die kanonisierte Adresse: Ablehnung doppelter
/// Zuordnungen (inkl. abweichender Schreibweisen und archivierter Projekte), Konfliktmarkierung
/// und -auflösung in Altbeständen sowie der Backfill der kanonischen Schlüssel.</summary>
public sealed class RepositoryUniquenessTests
{
    private static ProjectService CreateSut(SoftwareschmiedeDbContext db)
        => new(db, NullLogger<ProjectService>.Instance);

    private static RepositoryUniquenessService CreateUniqueness(SoftwareschmiedeDbContext db)
        => new(db, new RepositoryCanonicalizer(null), NullLogger<RepositoryUniquenessService>.Instance);

    private static async Task<Project> AddProjectAsync(SoftwareschmiedeDbContext db, string name, ProjectStatus status = ProjectStatus.Active)
    {
        var project = new Project { Id = Guid.NewGuid(), Name = name, Status = status, CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return project;
    }

    /// <summary>Die Kanonisierung bildet Mischformen desselben Remotes (Großbuchstaben, .git,
    /// trailing Slash, SCP-SSH-Alias) auf denselben Schlüssel ab.</summary>
    [Theory]
    [InlineData("https://github.com/Owner/Repo", "https://github.com/owner/repo.git")]
    [InlineData("https://github.com/Owner/Repo/", "git@github.com:owner/repo.git")]
    [InlineData("git@github.com:owner/repo", "https://github.com/owner/repo")]
    public void Canonicalize_MapsMixedFormsToSameKey(string first, string second)
    {
        var canonicalizer = new RepositoryCanonicalizer(null);

        canonicalizer.Canonicalize("Softwareschmiede.GitHub", first)
            .Should().Be(canonicalizer.Canonicalize("Softwareschmiede.GitHub", second));
    }

    /// <summary>Verschiedene Remotes ergeben verschiedene Schlüssel.</summary>
    [Fact]
    public void Canonicalize_DistinguishesDifferentRemotes()
    {
        var canonicalizer = new RepositoryCanonicalizer(null);

        var first = canonicalizer.Canonicalize("Softwareschmiede.GitHub", "https://github.com/owner/repo");
        var second = canonicalizer.Canonicalize("Softwareschmiede.GitHub", "https://github.com/owner/repo2");
        var otherHost = canonicalizer.Canonicalize("Softwareschmiede.GitHub", "https://ghes.example.com/owner/repo");

        first.Should().NotBe(second);
        first.Should().NotBe(otherHost);
    }

    /// <summary>Legacy-Typ GitHub und Prefix Softwareschmiede.GitHub teilen dieselbe Familie.</summary>
    [Fact]
    public void Canonicalize_PluginFamily_UnifiesLegacyGitHubType()
    {
        var canonicalizer = new RepositoryCanonicalizer(null);

        var legacy = canonicalizer.Canonicalize("GitHub", "https://github.com/owner/repo");
        var modern = canonicalizer.Canonicalize("Softwareschmiede.GitHub", "https://github.com/owner/repo");

        legacy.Should().Be(modern);
    }

    /// <summary>Die exakt gleiche Adresse kann nicht zweimal — auch nicht projektübergreifend — zugeordnet werden.</summary>
    [Fact]
    public async Task AddRepositoryAsync_RejectsDuplicateAssignment_AcrossProjects()
    {
        await using var db = TestDbContextFactory.Create();
        var sut = CreateSut(db);
        var first = await AddProjectAsync(db, "Projekt A");
        var second = await AddProjectAsync(db, "Projekt B");
        await sut.AddRepositoryAsync(first.Id, "Softwareschmiede.GitHub", "https://github.com/owner/repo", "repo", ct: TestContext.Current.CancellationToken);

        var act = () => sut.AddRepositoryAsync(second.Id, "Softwareschmiede.GitHub", "https://github.com/owner/repo", "repo", ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<RepositoryAlreadyAssignedException>();
        ex.Which.Message.Should().Contain("Projekt A");
        ex.Which.Message.Should().NotContain("Mehrfachzuordnung aus einem älteren Datenbestand");
        (await db.GitRepositories.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
    }

    /// <summary>Abweichende Schreibweisen derselben Adresse (Großbuchstaben, .git, SSH) werden kanonisch erkannt und abgelehnt.</summary>
    [Theory]
    [InlineData("https://github.com/Owner/Repo")]
    [InlineData("https://github.com/owner/repo.git")]
    [InlineData("git@github.com:owner/repo.git")]
    public async Task AddRepositoryAsync_RejectsDuplicateAssignment_InMixedWritings(string duplicateUrl)
    {
        await using var db = TestDbContextFactory.Create();
        var sut = CreateSut(db);
        var first = await AddProjectAsync(db, "Projekt A");
        var second = await AddProjectAsync(db, "Projekt B");
        await sut.AddRepositoryAsync(first.Id, "Softwareschmiede.GitHub", "https://github.com/owner/repo", "repo", ct: TestContext.Current.CancellationToken);

        var act = () => sut.AddRepositoryAsync(second.Id, "Softwareschmiede.GitHub", duplicateUrl, "repo", ct: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<RepositoryAlreadyAssignedException>();
    }

    /// <summary>Archivierung gibt eine Adresse nicht frei: das archivierte Projekt hält die Zuordnung.</summary>
    [Fact]
    public async Task AddRepositoryAsync_RejectsDuplicate_WhenOwningProjectIsArchived()
    {
        await using var db = TestDbContextFactory.Create();
        var sut = CreateSut(db);
        var archived = await AddProjectAsync(db, "Altprojekt", ProjectStatus.Archived);
        var second = await AddProjectAsync(db, "Neuprojekt");
        await sut.AddRepositoryAsync(archived.Id, "Softwareschmiede.GitHub", "https://github.com/owner/repo", "repo", ct: TestContext.Current.CancellationToken);

        var act = () => sut.AddRepositoryAsync(second.Id, "Softwareschmiede.GitHub", "https://github.com/owner/repo", "repo", ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<RepositoryAlreadyAssignedException>();
        ex.Which.Message.Should().Contain("archivierte");
    }

    /// <summary>Verschiedene Repositories verschiedener Owner sind weiterhin zuordenbar.</summary>
    [Fact]
    public async Task AddRepositoryAsync_AllowsDistinctRepositories()
    {
        await using var db = TestDbContextFactory.Create();
        var sut = CreateSut(db);
        var first = await AddProjectAsync(db, "Projekt A");
        var second = await AddProjectAsync(db, "Projekt B");
        await sut.AddRepositoryAsync(first.Id, "Softwareschmiede.GitHub", "https://github.com/owner/repo-one", "repo-one", ct: TestContext.Current.CancellationToken);
        await sut.AddRepositoryAsync(second.Id, "Softwareschmiede.GitHub", "https://github.com/owner/repo-two", "repo-two", ct: TestContext.Current.CancellationToken);

        (await db.GitRepositories.CountAsync(TestContext.Current.CancellationToken)).Should().Be(2);
        var keys = await db.GitRepositories.Select(x => x.CanonicalAddress).ToListAsync(TestContext.Current.CancellationToken);
        keys.Should().OnlyHaveUniqueItems();
        keys.Should().NotContainNulls();
    }

    /// <summary>Der Backfill kanonisiert Altbestände ohne Duplikate und hinterlässt keine Konfliktmarkierung.</summary>
    [Fact]
    public async Task Backfill_CanonicalizesLegacyRows_WithoutConflicts()
    {
        await using var db = TestDbContextFactory.Create();
        var project = await AddProjectAsync(db, "Legacy");
        db.GitRepositories.Add(new GitRepository
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            PluginType = "Softwareschmiede.GitHub",
            RepositoryUrl = "https://github.com/Owner/Repo.git",
            RepositoryName = "Repo",
            Active = true,
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var uniqueness = CreateUniqueness(db);

        var changed = await uniqueness.EnsureCanonicalAddressesAsync(TestContext.Current.CancellationToken);

        changed.Should().BeGreaterThan(0);
        var row = await db.GitRepositories.SingleAsync(TestContext.Current.CancellationToken);
        row.CanonicalAddress.Should().Be("github|github.com/owner/repo");
        row.UniquenessConflict.Should().BeFalse();
        // Idempotenz: ein zweiter Lauf ändert nichts mehr.
        (await uniqueness.EnsureCanonicalAddressesAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Der Backfill markiert historische Mehrfachzuordnungen als sichtbaren Konflikt, ohne etwas zu löschen.</summary>
    [Fact]
    public async Task Backfill_MarksLegacyDuplicates_AsConflictsWithoutDeletingAnything()
    {
        await using var db = TestDbContextFactory.Create();
        var first = await AddProjectAsync(db, "Projekt A");
        var second = await AddProjectAsync(db, "Projekt B");
        foreach (var (projectId, url) in new[] { (first.Id, "https://github.com/owner/repo"), (second.Id, "https://github.com/Owner/repo.git") })
        {
            db.GitRepositories.Add(new GitRepository
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                PluginType = "Softwareschmiede.GitHub",
                RepositoryUrl = url,
                RepositoryName = "repo",
                Active = true,
            });
        }

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var uniqueness = CreateUniqueness(db);

        await uniqueness.EnsureCanonicalAddressesAsync(TestContext.Current.CancellationToken);

        var rows = await db.GitRepositories.ToListAsync(TestContext.Current.CancellationToken);
        rows.Should().HaveCount(2, "der Backfill ist niemals zerstörerisch");
        rows.Should().OnlyContain(x => x.UniquenessConflict);
        rows.Select(x => x.CanonicalAddress).Distinct().Should().HaveCount(1);
        var conflicts = await uniqueness.GetConflictsAsync(TestContext.Current.CancellationToken);
        conflicts.Should().HaveCount(2);
        conflicts.Select(x => x.ProjectName).Should().Contain(["Projekt A", "Projekt B"]);
    }

    /// <summary>Das Entfernen einer Zuordnung löst den Konflikt auf: die verbleibende Zeile verliert die Markierung.</summary>
    [Fact]
    public async Task RemoveRepositoryAsync_ResolvesConflict_WhenOnlyOneAssignmentRemains()
    {
        await using var db = TestDbContextFactory.Create();
        var first = await AddProjectAsync(db, "Projekt A");
        var second = await AddProjectAsync(db, "Projekt B");
        var rows = new List<GitRepository>();
        foreach (var projectId in new[] { first.Id, second.Id })
        {
            var row = new GitRepository
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                PluginType = "Softwareschmiede.GitHub",
                RepositoryUrl = "https://github.com/owner/repo",
                RepositoryName = "repo",
                Active = true,
            };
            rows.Add(row);
            db.GitRepositories.Add(row);
        }

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var uniqueness = CreateUniqueness(db);
        await uniqueness.EnsureCanonicalAddressesAsync(TestContext.Current.CancellationToken);
        var sut = CreateSut(db);

        await sut.RemoveRepositoryAsync(rows[0].Id, TestContext.Current.CancellationToken);

        var remaining = await db.GitRepositories.SingleAsync(TestContext.Current.CancellationToken);
        remaining.UniquenessConflict.Should().BeFalse("mit nur noch einer Zuordnung ist der Konflikt aufgelöst");
        (await uniqueness.GetConflictsAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    /// <summary>Neue Zuordnungen werden auch gegen konfliktmarkierte Altbestandszeilen abgelehnt.</summary>
    [Fact]
    public async Task AddRepositoryAsync_RejectsAssignment_AgainstConflictedLegacyRows()
    {
        await using var db = TestDbContextFactory.Create();
        var first = await AddProjectAsync(db, "Projekt A");
        var second = await AddProjectAsync(db, "Projekt B");
        foreach (var projectId in new[] { first.Id, second.Id })
        {
            db.GitRepositories.Add(new GitRepository
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                PluginType = "Softwareschmiede.GitHub",
                RepositoryUrl = "https://github.com/owner/repo",
                RepositoryName = "repo",
                Active = true,
            });
        }

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var uniqueness = CreateUniqueness(db);
        await uniqueness.EnsureCanonicalAddressesAsync(TestContext.Current.CancellationToken);
        var third = await AddProjectAsync(db, "Projekt C");
        var sut = CreateSut(db);

        var act = () => sut.AddRepositoryAsync(third.Id, "Softwareschmiede.GitHub", "git@github.com:owner/repo.git", "repo", ct: TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<RepositoryAlreadyAssignedException>();
        ex.Which.IsConflicted.Should().BeTrue();
        ex.Which.Message.Should().Contain("Mehrfachzuordnung");
    }
}
