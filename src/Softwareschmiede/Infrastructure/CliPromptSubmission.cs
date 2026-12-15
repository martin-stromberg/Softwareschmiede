namespace Softwareschmiede.Infrastructure;

/// <summary>Aufrufbezogenes Ergebnis eines einzelnen Prompt-Versands an eine CLI-Session, aufgetrennt in
/// die beiden unabhängig voneinander beobachtbaren Phasen <em>Übergabe</em> und <em>Turn</em>.
///
/// <para><see cref="Handover"/> ist das Übergabe-Ergebnis: Es wird erfolgreich abgeschlossen, sobald der
/// Transport-Schreibvorgang des Prompts vollständig abgeschlossen ist (ACP-Modus: der korrelierte
/// <c>session/prompt</c>-Frame ist unter dem Schreib-Lock in den Prozess-Eingabestrom geschrieben;
/// Konsolen-Modus: Prompt- plus Submit-Bytes sind im ConPTY-Eingabestrom geschrieben). Es endet fehlerhaft
/// oder abgebrochen, wenn die Übergabe fehlschlägt — das schließt Ausnahmen vor oder während des Schreibens
/// ein. Ausnahmen, die den Schreibversuch vertragsseitig gar nicht erst beginnen lassen (Validierung,
/// verworfene Session, ACP-Turn-Zulassungsablehnung bei einem in-flight Turn), werden bereits synchron aus
/// <c>WritePromptAsync</c>/<c>SendPromptAsync</c> geworfen; beide Kanäle bedeuten fachlich dasselbe:
/// <em>Übergabe fehlgeschlagen/nicht bestätigt</em>.</para>
///
/// <para><see cref="TurnCompletion"/> ist das Turn-Ergebnis: Es endet im ACP-Modus mit der korrelierten
/// <c>session/prompt</c>-Response (<c>stopReason</c>) bzw. einem terminalen Verbindungsende und im
/// Konsolen-Modus mit der Übergabe (dort existiert kein protokollierbarer Turn-Zustand). Erfolg oder
/// Misserfolg des Turns verändern ein einmal bestätigtes Übergabe-Ergebnis nicht mehr.</para>
///
/// <para>Das dem Aufruf übergebene Abbruchtoken gilt ausschließlich für die Übergabephase: Ein Abbruch vor
/// oder während des Schreibens ist eine fehlgeschlagene Übergabe; nach bestätigter Übergabe bleibt der
/// Request beim Agenten wirksam und <see cref="TurnCompletion"/> endet mit dem realen Turn-Ausgang,
/// unabhängig davon, ob der Aufrufer noch wartet.</para></summary>
public sealed class CliPromptSubmission
{
    /// <summary>Erstellt ein Versandergebnis aus den beiden Phasen-Tasks.</summary>
    /// <param name="handover">Die Übergabephase: erfolgreich = Übergabe bestätigt; fehlerhaft/abgebrochen = Übergabe fehlgeschlagen.</param>
    /// <param name="turnCompletion">Die Turn-Phase: endet mit dem Turn-Abschluss; im Konsolen-Modus identisch mit <paramref name="handover"/>.</param>
    public CliPromptSubmission(Task handover, Task turnCompletion)
    {
        ArgumentNullException.ThrowIfNull(handover);
        ArgumentNullException.ThrowIfNull(turnCompletion);
        Handover = handover;
        TurnCompletion = turnCompletion;
    }

    /// <summary>Die Übergabephase des Prompt-Versands (siehe Klassendokumentation).</summary>
    public Task Handover { get; }

    /// <summary>Die Turn-Phase des Prompt-Versands (siehe Klassendokumentation).</summary>
    public Task TurnCompletion { get; }

    /// <summary>Erzeugt ein bereits vollständig abgeschlossenes Versandergebnis (z. B. für Replay-Sessions ohne echten Transport).</summary>
    public static CliPromptSubmission CreateCompleted() => new(Task.CompletedTask, Task.CompletedTask);
}
