using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der verbindlichen Absenderprüfung der Orchestrierung: Owner-Gleichheit über
/// verifizierbare Node-IDs, eigene GitHub-App als verifizierter <c>&lt;app-slug&gt;[bot]</c>,
/// versionierte Bot-Allowlist sowie die Negativfälle (Organisationsmitglieder ohne
/// Owner-Gleichheit, gefälschte Logins, fehlende Identitäten).</summary>
public sealed class OrchestrationSenderPolicyTests
{
    private static readonly ScmNormalizedRepository Repository = new(
        "R_repo", "123", "owner/repo", "main", new ScmEventActor("U_owner", "1", "owner", "User"));

    private static ScmNormalizedEvent CreateEvent(ScmEventActor sender, ScmEventActor? owner = null)
        => new(
            ScmNormalizedEventContractVersion.Current,
            "event-key",
            1,
            "delivery-1",
            "issues.opened",
            ScmNormalizedEventKinds.IssueOpened,
            null, null, null, null, null,
            owner is null ? Repository : Repository with { Owner = owner },
            "42",
            sender,
            new ScmNormalizedReference("Issue", 7, "I_7", "https://example.test/7", "Titel"),
            DateTimeOffset.UtcNow,
            null, null, null, null, null,
            null,
            "{}",
            false,
            "hash",
            null, null, null);

    /// <summary>Owner-Gleichheit über die Node-ID ist zugelassen — User-Owner.</summary>
    [Fact]
    public void Evaluate_ShouldAllowOwnerMatch_ByNodeId()
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("U_owner", "1", "owner", "User")),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeTrue();
        verdict.Reason.Should().Contain("owner-match");
    }

    /// <summary>Owner-Gleichheit gilt auch für das Organisationskonto selbst.</summary>
    [Fact]
    public void Evaluate_ShouldAllowOwnerMatch_ForOrganizationOwner()
    {
        var orgRepository = new ScmEventActor("O_org", "99", "my-org", "Organization");
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("O_org", "99", "my-org", "Organization"), owner: orgRepository),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeTrue();
    }

    /// <summary>Owner-Gleichheit wird ausschließlich über Node-IDs bewertet: Ein gefälschter
    /// Login mit fremder Node-ID ist niemals ausreichend.</summary>
    [Fact]
    public void Evaluate_ShouldRejectForgedLogin_WhenNodeIdDiffers()
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("U_attacker", "666", "owner", "User")),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeFalse();
    }

    /// <summary>Ein Organisationsmitglied ohne Owner-Gleichheit ist in v1 nicht zugelassen.</summary>
    [Fact]
    public void Evaluate_ShouldRejectOrganizationMember_WithoutOwnerMatch()
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("U_member", "77", "org-member", "User")),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeFalse();
        verdict.Reason.Should().Contain("sender-not-authorized");
    }

    /// <summary>Die eigene GitHub-App als verifizierter <c>&lt;app-slug&gt;[bot]</c> ist zugelassen.</summary>
    [Fact]
    public void Evaluate_ShouldAllowOwnAppBot_WhenVerified()
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("U_app", "555", "softwareschmiede[bot]", "Bot")),
            new OrchestrationSenderVerificationContext("softwareschmiede[bot]"));

        verdict.Allowed.Should().BeTrue();
        verdict.Reason.Should().Contain("own-app");
    }

    /// <summary>Ohne verifizierbare App-Metadaten ist die Eigene-App-Regel nicht erfüllbar (fail-closed).</summary>
    [Fact]
    public void Evaluate_ShouldRejectAppBotLogin_WhenNotVerifiable()
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("U_app", "555", "softwareschmiede[bot]", "Bot")),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeFalse();
    }

    /// <summary>Ein gefälschter App-Bot-Login ohne passenden verifizierten Kontext wird abgelehnt.</summary>
    [Fact]
    public void Evaluate_ShouldRejectForgedAppBotLogin_WhenContextDiffers()
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("U_fake", "666", "softwareschmiede[bot]", "Bot")),
            new OrchestrationSenderVerificationContext("andereslug[bot]"));

        verdict.Allowed.Should().BeFalse();
    }

    /// <summary>Die allowlisteten GitHub-Automatisierungskonten sind mit Bot-Typ zugelassen.</summary>
    [Theory]
    [InlineData("dependabot[bot]")]
    [InlineData("github-actions[bot]")]
    [InlineData("app/github-actions")]
    [InlineData("github-advanced-security[bot]")]
    public void Evaluate_ShouldAllowAllowlistedBots(string login)
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("U_bot", "1", login, "Bot")),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeTrue(login + " muss zugelassen sein");
        verdict.Reason.Should().Contain("automation-allowlist");
    }

    /// <summary>Ein allowlisteter Login ohne verifizierbaren Bot-Typ ist eine gefälschte Identität.</summary>
    [Theory]
    [InlineData("User")]
    [InlineData("Mannequin")]
    [InlineData(null)]
    public void Evaluate_ShouldRejectAllowlistLogin_WithoutBotType(string? type)
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("U_fake", "99", "dependabot[bot]", type)),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeFalse();
    }

    /// <summary>Beliebige andere Bot-Logins außerhalb der Allowlist sind nicht zugelassen.</summary>
    [Fact]
    public void Evaluate_ShouldRejectArbitraryBotLogin()
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor("U_bot", "1", "boesewicht[bot]", "Bot")),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeFalse();
    }

    /// <summary>Ein fehlender Sender ist niemals berechtigt.</summary>
    [Fact]
    public void Evaluate_ShouldRejectMissingSender()
    {
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor(null, null, null, null)),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeFalse();
    }

    /// <summary>Fehlende Node-IDs erzeugen keine Owner-Gleichheit — auch nicht bei beiderseits leeren Werten.</summary>
    [Fact]
    public void Evaluate_ShouldNotMatchOwner_WhenNodeIdsMissing()
    {
        var emptyOwner = new ScmEventActor(null, null, "owner", "User");
        var verdict = OrchestrationSenderPolicy.Evaluate(
            CreateEvent(new ScmEventActor(null, null, "owner", "User"), owner: emptyOwner),
            OrchestrationSenderVerificationContext.Empty);

        verdict.Allowed.Should().BeFalse();
    }
}
