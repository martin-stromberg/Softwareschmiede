using FluentAssertions;
using Softwareschmiede.App.Localization;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Sichtbarkeitstests der Dauerfehler-Eskalation und der PATH-Verschmutzungswarnung in
/// der Projektansicht (Issue #604, AK-3/AK-5): Der eskalierte Zustand erhält eine eigene,
/// handlungsleitende lokalisierte Rahmung statt der transitorischen Sessionfehler-Rahmung; die
/// Verschmutzungswarnung mit Abhilfe erscheint unabhängig vom aktuellen Fehlerzustand.</summary>
public sealed class ProjectDetailOrchestrationEscalationTests
{
    private static ProjectOrchestrationInsight CreateInsight(
        string? lastError = null,
        int identicalFailureEscalationCount = 0,
        IReadOnlyList<string>? pollutionEntries = null)
        => new(
            PersistedSessionId: "session-1",
            RuntimeSessionId: null,
            "Wartet auf Ereignisse",
            lastError,
            lastError is null ? 0 : identicalFailureEscalationCount,
            ControlledCompletionRequested: false,
            IsPaused: false,
            PausedUntilUtc: null,
            ProjectOrchestrationTransitionState.None,
            string.Empty,
            0, 0, 0, 0,
            LastUserPromptError: null,
            IdenticalFailureEscalationCount: identicalFailureEscalationCount,
            SessionPathPollutionEntries: pollutionEntries);

    /// <summary>AK-3: Ab der Eskalationsschwelle (dritter identischer Fehlschlag) trägt die
    /// Projektansicht die Dauerfehler-Rahmung mit Wiederholungszähler und Selbstheilungszusage —
    /// nicht mehr die transitorische „wird automatisch neu aufgebaut"-Rahmung, die den
    /// unheilbaren Zustand verharmlosen würde.</summary>
    [Fact]
    public void BuildOpenOrchestrationErrorText_Escalated_ShowsDurableFailureFraming()
    {
        var insight = CreateInsight(
            lastError: "Deterministischer Dauerfehler: technische Ursache mit Abhilfe",
            identicalFailureEscalationCount: OrchestrationErrorEscalationPolicy.EscalationThreshold);

        var text = ProjectDetailViewModel.BuildOpenOrchestrationErrorText(insight);

        text.Should().NotBeNull();
        text.Should().Contain("Dauerhafte Verarbeitungsunterbrechung",
            "die eskalierende Rahmung benennt den terminalen Charakter ehrlich");
        text.Should().Contain("3 Mal in Folge",
            "die Wiederholungsanzahl ist Teil der Eskalationsaussage");
        text.Should().Contain("technische Ursache mit Abhilfe",
            "die technischen Details und die Abhilfe des Hosts bleiben vollständig sichtbar");
    }

    /// <summary>Unterhalb der Eskalationsschwelle bleibt die transitorische Rahmung unverändert —
    /// kurze Störungen dürfen nicht übereskalieren (Alarmmüdigkeits-Risiko des Issues).</summary>
    [Fact]
    public void BuildOpenOrchestrationErrorText_BelowThreshold_KeepsTransientFraming()
    {
        var insight = CreateInsight(
            lastError: "Verbindungsfehler",
            identicalFailureEscalationCount: OrchestrationErrorEscalationPolicy.EscalationThreshold - 1);

        var text = ProjectDetailViewModel.BuildOpenOrchestrationErrorText(insight);

        text.Should().NotBeNull();
        text.Should().Contain("Sessionfehler");
        text.Should().NotContain("Dauerhafte Verarbeitungsunterbrechung",
            "erst die dritte identische Wiederholung darf als Dauerfehler gerahmt werden");
    }

    /// <summary>AK-1-Sichtbarkeit: Die Verschmutzungswarnung nennt die konkreten session-internen
    /// Einträge und die geführte Abhilfe (Registry-Sicherung, selektives Entfernen, vollständiger
    /// Anwendungsneustart, explizite Executable-Konfiguration).</summary>
    [Fact]
    public void BuildOpenOrchestrationErrorText_Polluted_ShowsWarningWithRemediation()
    {
        var entry = @"C:\Users\Martin\AppData\Local\Softwareschmiede\orchestration-sessions\9811a494\plugins\devin-acp\home\bin";
        var insight = CreateInsight(pollutionEntries: [entry]);

        var text = ProjectDetailViewModel.BuildOpenOrchestrationErrorText(insight);

        text.Should().NotBeNull();
        text.Should().Contain("Isolationsbruch erkannt");
        text.Should().Contain(entry,
            "die Abhilfe muss exakt die zu entfernenden Einträge benennen");
        text.Should().Contain(@"HKCU\Environment\Path",
            "die Abhilfe benennt den zu sichernden Registry-Wert");
        text.Should().Contain("vollständig neu",
            "der Prozess-Snapshot erfordert den vollständigen Anwendungsneustart — ein bloßes Umschalten reicht nicht");
    }

    /// <summary>Die Verschmutzungswarnung erscheint auch ohne aktiven Fehlerzustand — die Lage
    /// ist eine latente Gefährdung des nächsten Neustarts, kein akuter Sessionfehler.</summary>
    [Fact]
    public void BuildOpenOrchestrationErrorText_PollutionWithoutError_StillVisible()
    {
        var insight = CreateInsight(
            lastError: null,
            pollutionEntries: [@"C:\x\orchestration-sessions\abc\bin"]);

        var text = ProjectDetailViewModel.BuildOpenOrchestrationErrorText(insight);

        text.Should().NotBeNull("der Befund ist auch im fehlerfreien Lauf handlungsleitend");
        text.Should().Contain("Isolationsbruch erkannt");
    }

    /// <summary>AK-5: Beide neuen Schlüssel existieren in der deutschen und der englischen
    /// Ressource mit nicht-leeren, voneinander abweichenden Übersetzungen.</summary>
    [Theory]
    [InlineData("Orch_ErrorEscalatedFormat")]
    [InlineData("Orch_PathPollutionWarningFormat")]
    public void NewEscalationKeys_ExistInGermanAndEnglishResources(string key)
    {
        var german = UiStrings.Get(key);
        german.Should().NotBeNullOrWhiteSpace().And.NotBe(key,
            "fehlende Schlüssel fallen bei UiStrings.Get auf den Schlüsselnamen zurück");

        var enResource = new System.Resources.ResourceManager(
            "Softwareschmiede.App.Localization.UiStrings",
            typeof(UiStrings).Assembly);
        var english = enResource.GetString(key, new System.Globalization.CultureInfo("en"));
        english.Should().NotBeNullOrWhiteSpace("der englische Schlüssel muss gepflegt sein");
        english.Should().NotBe(german,
            "eine unübersetzte Kopie des deutschen Texts erfüllt die Lokalisierungsanforderung nicht");
    }
}
