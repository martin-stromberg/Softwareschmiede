using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Exceptions;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der Prompt-Speicherarchitektur: globaler Prompt als eigene Entität nach dem
/// PromptTemplate-Muster (niemals in AppSetting.Value), projektbezogener Prompt als eigene Spalte,
/// 64-KiB-UTF-8-Validierung mit Ablehnung statt Trunkierung sowie Persistenz von SessionId und Pause.</summary>
public sealed class OrchestrationPromptTests
{
    private static async Task<Project> AddProjectAsync(Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext db, string name)
    {
        var project = new Project { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return project;
    }

    /// <summary>Ein Prompt von exakt 64 KiB UTF-8 wird akzeptiert, ein Byte mehr verständlich abgelehnt.</summary>
    [Fact]
    public void Validate_AcceptsExactly64KiB_AndRejectsOneByteMore()
    {
        var exactly = new string('a', OrchestrationPromptValidator.MaximumUtf8Bytes);
        var tooLong = new string('a', OrchestrationPromptValidator.MaximumUtf8Bytes + 1);

        var accept = () => OrchestrationPromptValidator.Validate(exactly);
        accept.Should().NotThrow();

        var reject = () => OrchestrationPromptValidator.Validate(tooLong);
        var ex = reject.Should().Throw<PromptTooLongException>().Which;
        ex.Message.Should().Contain("64 KiB");
        ex.Message.Should().Contain("nicht");
    }

    /// <summary>Die Grenze misst UTF-8-Bytes, nicht Zeichen: Multibyte-Zeichen zählen mehrfach.</summary>
    [Fact]
    public void Validate_MeasuresUtf8Bytes_NotCharacters()
    {
        // 'ü' ist in UTF-8 zwei Bytes: 32 KiB Zeichen ergeben 64 KiB + 1 Byte ... gezielt justieren.
        var multibyteWithinLimit = new string('ü', OrchestrationPromptValidator.MaximumUtf8Bytes / 2);
        var multibyteOverLimit = new string('ü', OrchestrationPromptValidator.MaximumUtf8Bytes / 2 + 1);

        var accept = () => OrchestrationPromptValidator.Validate(multibyteWithinLimit);
        accept.Should().NotThrow("exakt 64 KiB in Multibyte-Zeichen sind zulässig");

        var reject = () => OrchestrationPromptValidator.Validate(multibyteOverLimit);
        reject.Should().Throw<PromptTooLongException>("die Bytegrenze ist auch für Multibyte-Text verbindlich");
    }

    /// <summary>Leere und fehlende Prompts sind zulässig.</summary>
    [Fact]
    public void Validate_AcceptsNullAndEmpty()
    {
        var act = () => OrchestrationPromptValidator.Validate(null);
        act.Should().NotThrow();
        var empty = () => OrchestrationPromptValidator.Validate(string.Empty);
        empty.Should().NotThrow();
    }

    /// <summary>Der globale Prompt wird in der eigenen Entität mit Hash und UpdatedUtc persistiert —
    /// und landet niemals in AppSetting.Value.</summary>
    [Fact]
    public async Task GlobalPrompt_PersistsInOwnEntity_NeverInAppSettings()
    {
        await using var db = TestDbContextFactory.Create();
        var sut = new OrchestrationPromptService(db, NullLogger<OrchestrationPromptService>.Instance);
        var prompt = new string('x', 10_000) + "\nümläute";

        var entry = await sut.SetAsync(prompt, TestContext.Current.CancellationToken);

        entry.PromptText.Should().Be(prompt, "der Text wird exakt und unverkürzt gespeichert");
        entry.TextSha256.Should().NotBeNullOrEmpty();
        entry.UpdatedUtc.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        (await db.AppSettings.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "kein Prompttext darf in AppSetting.Value landen");
        var roundTripped = await sut.GetAsync(TestContext.Current.CancellationToken);
        roundTripped.Should().Be(prompt);
    }

    /// <summary>Ein globaler Prompt über dem AppSetting-Limit von 2000 Zeichen ist problemlos speicherbar.</summary>
    [Fact]
    public async Task GlobalPrompt_ExceedsAppSettingLimit_WithoutProblem()
    {
        await using var db = TestDbContextFactory.Create();
        var sut = new OrchestrationPromptService(db, NullLogger<OrchestrationPromptService>.Instance);
        var prompt = new string('y', 20_000);

        await sut.SetAsync(prompt, TestContext.Current.CancellationToken);

        (await sut.GetAsync(TestContext.Current.CancellationToken)).Should().HaveLength(20_000);
    }

    /// <summary>Übergroße globale Prompts werden abgelehnt und nicht trunkiert gespeichert.</summary>
    [Fact]
    public async Task GlobalPrompt_RejectsOversize_WithoutPersistingAnything()
    {
        await using var db = TestDbContextFactory.Create();
        var sut = new OrchestrationPromptService(db, NullLogger<OrchestrationPromptService>.Instance);
        var tooLong = new string('z', OrchestrationPromptValidator.MaximumUtf8Bytes + 1);

        var act = () => sut.SetAsync(tooLong, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<PromptTooLongException>();
        (await db.OrchestrationPrompts.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "eine abgelehnte Größenüberschreitung hinterlässt keinen (trunkierten) Datensatz");
    }

    /// <summary>Der projektbezogene Prompt, die SessionId und die Pause sind persistiert les-/schreibbar.</summary>
    [Fact]
    public async Task ProjectOrchestrationData_RoundTrips_PromptSessionIdAndPause()
    {
        await using var db = TestDbContextFactory.Create();
        var project = await AddProjectAsync(db, "Orchestration");
        var sut = new ProjectOrchestrationService(db, NullLogger<ProjectOrchestrationService>.Instance);
        var prompt = new string('p', 5000);

        await sut.SetOrchestrationPromptAsync(project.Id, prompt, TestContext.Current.CancellationToken);
        await sut.SetSessionIdAsync(project.Id, "session-123", TestContext.Current.CancellationToken);
        await sut.SetPausedAsync(project.Id, true, TestContext.Current.CancellationToken);

        (await sut.GetOrchestrationPromptAsync(project.Id, TestContext.Current.CancellationToken)).Should().Be(prompt);
        (await sut.GetSessionIdAsync(project.Id, TestContext.Current.CancellationToken)).Should().Be("session-123");
        (await sut.IsPausedAsync(project.Id, TestContext.Current.CancellationToken)).Should().BeTrue();

        // Persistenz prüfen: direkt aus der Datenbank lesen statt über denselben Service.
        var persisted = await db.Projects.AsNoTracking().SingleAsync(x => x.Id == project.Id, TestContext.Current.CancellationToken);
        persisted.OrchestrationPrompt.Should().Be(prompt);
        persisted.OrchestrationSessionId.Should().Be("session-123");
        persisted.OrchestrationPaused.Should().BeTrue();
    }

    /// <summary>Der Schalter der smarten Orchestrierung startet bei Neuanlage deaktiviert (sicherer
    /// Default) und ist persistiert in beide Richtungen umschaltbar.</summary>
    [Fact]
    public async Task SetSmartOrchestrationEnabledAsync_PersistsSecureDefaultAndRoundtrips()
    {
        await using var db = TestDbContextFactory.Create();
        var project = await AddProjectAsync(db, "Orchestration");
        var sut = new ProjectOrchestrationService(db, NullLogger<ProjectOrchestrationService>.Instance);

        // Sicherer Default: Neu angelegte Projekte starten deaktiviert (Opt-in-Prinzip).
        var initial = await db.Projects.AsNoTracking().SingleAsync(x => x.Id == project.Id, TestContext.Current.CancellationToken);
        initial.SmartOrchestrationEnabled.Should().BeFalse("neu angelegte Projekte starten deaktiviert — der sichere Default");

        await sut.SetOrchestrationPromptAsync(project.Id, "projektregel", TestContext.Current.CancellationToken);
        await sut.SetSmartOrchestrationEnabledAsync(project.Id, true, TestContext.Current.CancellationToken);
        (await db.Projects.AsNoTracking().SingleAsync(x => x.Id == project.Id, TestContext.Current.CancellationToken))
            .SmartOrchestrationEnabled.Should().BeTrue("die Aktivierung wird persistent wirksam");

        await sut.SetSmartOrchestrationEnabledAsync(project.Id, false, TestContext.Current.CancellationToken);
        (await db.Projects.AsNoTracking().SingleAsync(x => x.Id == project.Id, TestContext.Current.CancellationToken))
            .SmartOrchestrationEnabled.Should().BeFalse("die Deaktivierung wird persistent wirksam");
    }

    /// <summary>DF-4: Ohne globalen und projektbezogenen Ergänzungsprompt wird die Aktivierung
    /// fail-closed verweigert; der behebbare Befund nennt beide zulässigen Behebungswege.</summary>
    [Fact]
    public async Task SetSmartOrchestrationEnabledAsync_WithoutRulebook_IsDeniedWithActionableFinding()
    {
        await using var db = TestDbContextFactory.Create();
        var project = await AddProjectAsync(db, "Orchestration");
        var sut = new ProjectOrchestrationService(db, NullLogger<ProjectOrchestrationService>.Instance);

        var act = () => sut.SetSmartOrchestrationEnabledAsync(project.Id, true, TestContext.Current.CancellationToken);

        var ex = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        ex.Message.Should().Contain("implizites Standardverhalten", "der Befund benennt den Grund der Regelwerkpflicht");
        ex.Message.Should().Contain("globalen Orchestrierungs-Prompt").And.Contain("Projektbezogener Orchestrierungs-Prompt",
            "der Befund nennt beide zulässigen Eintragungsorte");
        ex.Message.Should().Contain("vorgehaltene Ereignisse bleiben erhalten", "der Befund nimmt die Alarmwirkung heraus");
        (await db.Projects.AsNoTracking().SingleAsync(x => x.Id == project.Id, TestContext.Current.CancellationToken))
            .SmartOrchestrationEnabled.Should().BeFalse("die verweigerte Aktivierung wird nicht persistent");
    }

    /// <summary>DF-4 akzeptiert das wirksame Regelwerk sowohl projektbezogen als auch global.</summary>
    [Fact]
    public async Task SetSmartOrchestrationEnabledAsync_AcceptsProjectOrGlobalRulebook()
    {
        await using var db = TestDbContextFactory.Create();
        var projectRule = await AddProjectAsync(db, "Projektregel");
        var globalRule = await AddProjectAsync(db, "Globalregel");
        var sut = new ProjectOrchestrationService(db, NullLogger<ProjectOrchestrationService>.Instance);
        var globalPrompt = new OrchestrationPromptService(db, NullLogger<OrchestrationPromptService>.Instance);

        await sut.SetOrchestrationPromptAsync(projectRule.Id, "projektregel", TestContext.Current.CancellationToken);
        await sut.SetSmartOrchestrationEnabledAsync(projectRule.Id, true, TestContext.Current.CancellationToken);
        await globalPrompt.SetAsync("globalregel", TestContext.Current.CancellationToken);
        await sut.SetSmartOrchestrationEnabledAsync(globalRule.Id, true, TestContext.Current.CancellationToken);

        (await sut.HasEffectiveOrchestrationRulebookAsync(projectRule.Id, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await sut.HasEffectiveOrchestrationRulebookAsync(globalRule.Id, TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    /// <summary>Der Schalterwechsel für ein unbekanntes Projekt wird verständlich gemeldet.</summary>
    [Fact]
    public async Task SetSmartOrchestrationEnabledAsync_Throws_WhenProjectUnknown()
    {
        await using var db = TestDbContextFactory.Create();
        var sut = new ProjectOrchestrationService(db, NullLogger<ProjectOrchestrationService>.Instance);

        var unknown = () => sut.SetSmartOrchestrationEnabledAsync(Guid.NewGuid(), true, TestContext.Current.CancellationToken);
        await unknown.Should().ThrowAsync<InvalidOperationException>("unbekannte Projekte werden verständlich gemeldet");
    }

    /// <summary>Der projektbezogene Prompt über der Grenze wird abgelehnt; der bisherige Wert bleibt erhalten.</summary>
    [Fact]
    public async Task ProjectPrompt_RejectsOversize_KeepingPreviousValue()
    {
        await using var db = TestDbContextFactory.Create();
        var project = await AddProjectAsync(db, "Orchestration");
        var sut = new ProjectOrchestrationService(db, NullLogger<ProjectOrchestrationService>.Instance);
        await sut.SetOrchestrationPromptAsync(project.Id, "bisheriger prompt", TestContext.Current.CancellationToken);

        var act = () => sut.SetOrchestrationPromptAsync(project.Id, new string('q', OrchestrationPromptValidator.MaximumUtf8Bytes + 1), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<PromptTooLongException>();
        (await sut.GetOrchestrationPromptAsync(project.Id, TestContext.Current.CancellationToken)).Should().Be("bisheriger prompt");
    }

    /// <summary>Leer bedeutet beim projektbezogenen Prompt „kein zusätzlicher Prompt" und der globale darf leer sein.</summary>
    [Fact]
    public async Task EmptyPrompts_AreValid_AndMeanNoPrompt()
    {
        await using var db = TestDbContextFactory.Create();
        var project = await AddProjectAsync(db, "Orchestration");
        var projectService = new ProjectOrchestrationService(db, NullLogger<ProjectOrchestrationService>.Instance);
        var globalService = new OrchestrationPromptService(db, NullLogger<OrchestrationPromptService>.Instance);

        await projectService.SetOrchestrationPromptAsync(project.Id, "zwischenstand", TestContext.Current.CancellationToken);
        await projectService.SetOrchestrationPromptAsync(project.Id, string.Empty, TestContext.Current.CancellationToken);
        await globalService.SetAsync(string.Empty, TestContext.Current.CancellationToken);

        (await projectService.GetOrchestrationPromptAsync(project.Id, TestContext.Current.CancellationToken)).Should().BeEmpty();
        (await db.Projects.AsNoTracking().SingleAsync(x => x.Id == project.Id, TestContext.Current.CancellationToken))
            .OrchestrationPrompt.Should().BeNull("leer wird als „kein zusätzlicher Prompt“ persistiert");
        (await globalService.GetAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    /// <summary>Die 128-Zeichen-Grenze für Kennungen wird an der SessionId durchgesetzt.</summary>
    [Fact]
    public async Task SessionId_RejectsOverlongIdentifiers()
    {
        await using var db = TestDbContextFactory.Create();
        var project = await AddProjectAsync(db, "Orchestration");
        var sut = new ProjectOrchestrationService(db, NullLogger<ProjectOrchestrationService>.Instance);

        var act = () => sut.SetSessionIdAsync(project.Id, new string('s', 129), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>UTF-8-Encoding der Grenzmessung ist nachweislich bytebasiert.</summary>
    [Fact]
    public void Validate_BoundaryBytes_AreMeasuredInUtf8()
    {
        var budget = OrchestrationPromptValidator.MaximumUtf8Bytes;
        var exactMultibyte = new string('ü', budget / 2);
        Encoding.UTF8.GetByteCount(exactMultibyte).Should().Be(budget);
        var fit = () => OrchestrationPromptValidator.Validate(exactMultibyte);
        fit.Should().NotThrow();
    }
}
