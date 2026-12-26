namespace Softwareschmiede.Application.Services;

/// <summary>Reine, testbare Eskalationsentscheidung für deterministisch identische, nicht
/// selbstheilende Dauerfehler der Orchestrierungs-Neustartschleife (Issue #604). Ein transiente
/// Fehlerlage unterscheidet sich von einem terminalen Konfigurationsfehler dadurch, dass der
/// redigierte Fehlertext über wiederholte kontrollierte Neustarts hinweg unverändert identisch
/// bleibt. Die Politik eskaliert diesen Fall in zwei Richtungen: Der Neustart-Takt verlängert sich
/// über die bisherige 5-Minuten-Kappe hinaus stufig auf 15 und 60 Minuten — die Schleife läuft
/// nicht endlos im gleichen Takt weiter, heilt aber nach einer externen Ursachenbehebung weiterhin
/// selbst — und der Zustand wird ab der Eskalationsschwelle als strukturierter Fakt für die
/// zentral sichtbare Meldung in der Projektansicht freigegeben.</summary>
public static class OrchestrationErrorEscalationPolicy
{
    /// <summary>Anzahl aufeinanderfolgender identischer Fehlschläge, ab der der Zustand als
    /// deterministischer Dauerfehler eskaliert wird. Zwei Wiederholungen können noch das
    /// Nachwirken einer transienten Störung sein; ab der dritten identischen Wiederholung ist
    /// ein unveränderter Konfigurationsfehler die mit Abstand wahrscheinlichste Ursache.</summary>
    public const int EscalationThreshold = 3;

    /// <summary>Anzahl identischer Fehlschläge, ab der die Eskalation auf die längste Stufe
    /// (60 Minuten) wechselt.</summary>
    public const int FullyEscalatedThreshold = 6;

    /// <summary>Reguläre Backoff-Kappe des nicht eskalierten Laufs (bisheriger Produktivwert).</summary>
    public static readonly TimeSpan RegularMaximumBackoff = TimeSpan.FromMinutes(5);

    /// <summary>Backoff-Kappe der ersten Eskalationsstufe (ab <see cref="EscalationThreshold"/>).</summary>
    public static readonly TimeSpan EscalatedMaximumBackoff = TimeSpan.FromMinutes(15);

    /// <summary>Backoff-Kappe der vollen Eskalationsstufe (ab <see cref="FullyEscalatedThreshold"/>).</summary>
    public static readonly TimeSpan FullyEscalatedMaximumBackoff = TimeSpan.FromMinutes(60);

    /// <summary><see langword="true"/>, wenn die Anzahl identischer Fehlschläge die
    /// Eskalationsschwelle erreicht oder überschritten hat.</summary>
    public static bool IsEscalated(int consecutiveIdenticalFailures)
        => consecutiveIdenticalFailures >= EscalationThreshold;

    /// <summary>Liefert die wirksame Backoff-Kappe für die gegebene Anzahl aufeinanderfolgender
    /// identischer Fehlschläge: 5 Minuten im transienten/normalen Lauf, 15 Minuten ab der
    /// Eskalationsschwelle, 60 Minuten in der vollen Eskalation. Die Kappe wächst mit der
    /// Wiederholungszahl — der Neustart wird damit niemals endlos im gleichen festen Takt
    /// wiederholt, ohne die Selbstheilung nach einer externen Ursachenbehebung aufzugeben.</summary>
    public static TimeSpan EffectiveMaximumBackoff(int consecutiveIdenticalFailures)
    {
        if (consecutiveIdenticalFailures >= FullyEscalatedThreshold)
            return FullyEscalatedMaximumBackoff;
        if (consecutiveIdenticalFailures >= EscalationThreshold)
            return EscalatedMaximumBackoff;
        return RegularMaximumBackoff;
    }

    /// <summary>Aktualisiert die Identisch-Fehler-Zählung: identische Signatur erhöht den Zähler,
    /// eine abweichende Signatur beginnt eine neue Zählung. Die Signatur ist der bereits
    /// geheimnisredigierte Fehlertext — deterministische Konfigurationsfehler erzeugen über alle
    /// Neustarts hinweg exakt denselben Text, während transiente Fehler in der Regel variieren.</summary>
    public static int NextIdenticalCount(string? previousSignature, string currentSignature, int previousCount)
        => string.Equals(previousSignature, currentSignature, StringComparison.Ordinal)
            ? previousCount + 1
            : 1;
}
