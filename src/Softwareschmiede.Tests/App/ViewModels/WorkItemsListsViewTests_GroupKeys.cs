using FluentAssertions;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Tests für die Ableitung der stabilen Gruppen-Persistenzschlüssel in <see cref="WorkItemListLayout"/>.</summary>
public sealed class WorkItemsListsViewTests_GroupKeys
{
    /// <summary>Die Repository-Schlüsselableitung liefert für eine bekannte Repository-Id den stabilen Schlüssel 'repo:{Id:D}'.</summary>
    [Fact]
    public void RepositoryGroupKey_ShouldReturnIdKey_ForKnownRepository()
    {
        var id = Guid.NewGuid();

        WorkItemListLayout.RepositoryGroupKey(id).Should().Be($"repo:{id:D}");
    }

    /// <summary>Ohne Repository-Id liefert die Ableitung den Fallback-Schlüssel 'repo:none'.</summary>
    [Fact]
    public void RepositoryGroupKey_ShouldReturnWithoutRepositorySentinel_ForMissingRepository()
    {
        WorkItemListLayout.RepositoryGroupKey(null).Should().Be(WorkItemListLayout.WithoutRepositoryKey);
    }

    /// <summary>Die KI-Schlüsselableitung liefert für ein bekanntes Plugin-Präfix den stabilen Schlüssel 'ai:{Präfix}'.</summary>
    [Fact]
    public void AiGroupKey_ShouldReturnPrefixKey_ForKnownPrefix()
    {
        WorkItemListLayout.AiGroupKey("Softwareschmiede.Codex").Should().Be("ai:Softwareschmiede.Codex");
    }

    /// <summary>Für leere/fehlende Präfixe liefert die KI-Ableitung den Fallback-Schlüssel 'ai:none'.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AiGroupKey_ShouldReturnNotExecutedSentinel_ForEmptyPrefix(string? prefix)
    {
        WorkItemListLayout.AiGroupKey(prefix).Should().Be(WorkItemListLayout.NotExecutedKey);
    }

    /// <summary>Die Auftragsart-Schlüsselableitung liefert je Auftragsart den Enum-Namen als stabilen Schlüssel 'kind:{Name}'.</summary>
    [Theory]
    [InlineData(WorkItemKind.Unspecified, "kind:Unspecified")]
    [InlineData(WorkItemKind.Manual, "kind:Manual")]
    [InlineData(WorkItemKind.Instruction, "kind:Instruction")]
    [InlineData(WorkItemKind.PullRequest, "kind:PullRequest")]
    [InlineData(WorkItemKind.Alert, "kind:Alert")]
    [InlineData(WorkItemKind.IssuePreparation, "kind:IssuePreparation")]
    public void KindGroupKey_ShouldReturnExpectedKey_ForEachKind(WorkItemKind kind, string expected)
    {
        WorkItemListLayout.KindGroupKey(kind).Should().Be(expected);
    }

    /// <summary>Bei einheitlichen Element-Schlüsseln liefert die Gruppenschlüssel-Auflösung den gemeinsamen Schlüssel.</summary>
    [Fact]
    public void ResolveGroupKey_ShouldReturnSharedKey_ForUniformItemKeys()
    {
        var items = new[]
        {
            new ActiveWorkItemPanelItem { KindGroupKey = "kind:Manual" },
            new ActiveWorkItemPanelItem { KindGroupKey = "kind:Manual" },
        };

        WorkItemListLayout.ResolveGroupKey(WorkItemListMode.Kind, items).Should().Be("kind:Manual");
    }

    /// <summary>Bei uneinheitlichen Element-Schlüsseln einer namensgleichen Gruppe liefert die Auflösung
    /// keinen Schlüssel — die Gruppe bleibt klappbar, ihr Zustand wird aber nicht persistiert.</summary>
    [Fact]
    public void ResolveGroupKey_ShouldReturnNull_ForDivergentItemKeys()
    {
        var items = new[]
        {
            new ActiveWorkItemPanelItem { RepositoryGroupName = "mein-repo", RepositoryGroupKey = $"repo:{Guid.NewGuid():D}" },
            new ActiveWorkItemPanelItem { RepositoryGroupName = "mein-repo", RepositoryGroupKey = $"repo:{Guid.NewGuid():D}" },
        };

        WorkItemListLayout.ResolveGroupKey(WorkItemListMode.Repository, items)
            .Should().BeNull("namensgleiche Gruppen mit divergenter Element-Identität dürfen keinen persistierbaren Schlüssel erhalten");
    }

    /// <summary>Eine Gruppe ohne Elemente liefert keinen Persistenzschlüssel.</summary>
    [Fact]
    public void ResolveGroupKey_ShouldReturnNull_ForEmptyItems()
    {
        WorkItemListLayout.ResolveGroupKey(WorkItemListMode.Repository, [])
            .Should().BeNull();
    }
}
