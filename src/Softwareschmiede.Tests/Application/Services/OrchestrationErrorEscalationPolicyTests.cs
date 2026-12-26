using FluentAssertions;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Unit-Tests der Eskalationspolitik deterministischer Dauerfehler (Issue #604, AK-3):
/// Identisch-Zählung, Eskalationsschwelle und die stufige Backoff-Kappe, die den Neustart
/// niemals endlos im gleichen festen Takt wiederholt.</summary>
public sealed class OrchestrationErrorEscalationPolicyTests
{
    /// <summary>Die Identisch-Zählung erhöht sich bei gleicher Signatur und beginnt bei einer
    /// abweichenden Signatur neu — genau die Unterscheidung transient/deterministisch.</summary>
    [Fact]
    public void NextIdenticalCount_IncrementsOnSameSignatureAndResetsOnDifferent()
    {
        OrchestrationErrorEscalationPolicy.NextIdenticalCount(null, "fehler-a", 0).Should().Be(1,
            "der erste Fehlschlag beginnt die Zählung");
        OrchestrationErrorEscalationPolicy.NextIdenticalCount("fehler-a", "fehler-a", 1).Should().Be(2,
            "die identische Wiederholung erhöht den Zähler");
        OrchestrationErrorEscalationPolicy.NextIdenticalCount("fehler-a", "fehler-b", 2).Should().Be(1,
            "ein abweichender Fehler ist keine identische Wiederholung und startet neu");
    }

    /// <summary>Die Eskalationsschwelle liegt beim dritten identischen Fehlschlag — zwei
    /// Wiederholungen können noch das Nachwirken transienter Störungen sein.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(10, true)]
    public void IsEscalated_FollowsTheThreshold(int count, bool expected)
    {
        OrchestrationErrorEscalationPolicy.IsEscalated(count).Should().Be(expected);
    }

    /// <summary>AK-3 Kernforderung: Die Backoff-Kappe eskaliert stufig (5 → 15 → 60 Minuten) —
    /// der Neustart wird bei einem unverändert identischen Dauerfehler niemals endlos im
    /// beobachteten festen 5-Minuten-Takt wiederholt.</summary>
    [Fact]
    public void EffectiveMaximumBackoff_EscalatesInStages()
    {
        OrchestrationErrorEscalationPolicy.EffectiveMaximumBackoff(1).Should().Be(TimeSpan.FromMinutes(5),
            "transiente Einzelfehler behalten die bisherige produktive Kappe");
        OrchestrationErrorEscalationPolicy.EffectiveMaximumBackoff(2).Should().Be(TimeSpan.FromMinutes(5),
            "auch die erste identische Wiederholung bleibt im regulären Takt");
        OrchestrationErrorEscalationPolicy.EffectiveMaximumBackoff(3).Should().Be(TimeSpan.FromMinutes(15),
            "ab der Eskalationsschwelle verlängert sich der Takt deutlich");
        OrchestrationErrorEscalationPolicy.EffectiveMaximumBackoff(5).Should().Be(TimeSpan.FromMinutes(15));
        OrchestrationErrorEscalationPolicy.EffectiveMaximumBackoff(6).Should().Be(TimeSpan.FromMinutes(60),
            "die volle Eskalation erreicht die längste Stufe");
        OrchestrationErrorEscalationPolicy.EffectiveMaximumBackoff(100).Should().Be(TimeSpan.FromMinutes(60),
            "die Kappe wächst nicht unbegrenzt — die Selbstheilung bleibt zeitnah möglich");
    }
}
