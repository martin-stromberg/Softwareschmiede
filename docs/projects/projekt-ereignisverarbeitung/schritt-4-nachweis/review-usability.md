# Usability-Review Schritt 4 — Host-Kontinuität

**Geprüfter Stand:** Branch `projekt-ereignisverarbeitung-schritt-4-host-kontinuitaet`, Commit `eb93d639`  
**Perspektive:** nicht-technische Anwenderin bzw. nicht-technischer Anwender; statische Prüfung der sichtbaren Texte, der Sichtbarkeits-/Löschlogik und der Anwenderdokumentation. Es wurden keine Produktions- oder E2E-Tests ausgeführt.

## Befunde

### 1. Hoch — Die empfohlene Aktion „Projekt pausieren“ ist im zentralen Fehlerfall nicht wirksam

Die Eskalationsmeldung empfiehlt: „… oder pausieren Sie das Projekt, wenn die Verarbeitung vorerst nicht erwünscht ist“ (`src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:1008-1012`). Gerade im in derselben Meldung genannten Fall eines nicht installierten oder nicht startbaren Agenten/CLI ist das jedoch keine wirksame Abhilfe: Der Host prüft die Pause erst **nach** `EnsureSessionAsync` (`src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:594`, Pause erst bei `:681-688`). Schlägt bereits der Session-/CLI-Start fehl, läuft der Fehler auch bei pausiertem Projekt weiter; die Meldung kann bestehen bleiben, obwohl die Anwenderin genau das getan hat, was die Meldung vorschlägt. Das erzeugt einen besonders schlechten UX-Effekt: Die Handlung wirkt wie ein bestätigter, aber ignorierter Wunsch.

**Konkreter Lösungs-/Formulierungsvorschlag:** Fachlich sollte die Pause vor dem Sessionstart geprüft werden. Erst dann ist diese Formulierung wahr:

> „Wenn das Projekt vorerst nicht verarbeitet werden soll, pausieren Sie es in der Orchestrierungs-Kachel der Projektdetailansicht. Die automatischen Startversuche werden dann ebenfalls angehalten.“

Falls das Verhalten bewusst nicht geändert wird, muss die Meldung stattdessen ehrlich auf die Deaktivierung verweisen — inklusive ihrer Konsequenz:

> „Wenn die Verarbeitung vorerst nicht erwünscht ist, deaktivieren Sie „Smarte Orchestrierung für dieses Projekt“ in der Projektdetailansicht. Hinweis: Neu eingehende Ereignisse werden dann nicht für eine spätere Verarbeitung vorgehalten.“

Die erste Variante ist aus Anwendersicht vorzuziehen, weil sie der angebotenen Pause-Semantik entspricht und keine unerwartete endgültige Ablehnung neuer Ereignisse auslöst.

### 2. Hoch — Die Handlungsanleitung ist zu abstrakt; ein nicht-technischer Anwender weiß nicht, wo er mit der Prüfung beginnen soll

Die Meldung benennt zwar das Projekt und beruhigt zunächst („gehen nicht verloren“), bleibt aber bei der eigentlichen Handlung vage: „Prüfen Sie die Orchestrierungs-Konfiguration des betroffenen Projekts (installiertes und aktiviertes Agenten-Plugin/CLI)“ (`ProjectOrchestrationSessionManager.cs:1008-1012`). Sie sagt nicht,

- wo genau diese Konfiguration zu finden ist,
- ob zuerst die Projektdetailansicht oder die globalen Einstellungen gemeint sind,
- ob die GitHub-Copilot-CLI oder die Devin-CLI gemeint ist,
- dass die Projektdetailansicht bereits eine konkretere technische Ursache anzeigen kann (`src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs:888-897`),
- was zu tun ist, wenn die Konfiguration für den Laien korrekt aussieht (Protokoll/Support).

**Konkreter Formulierungsvorschlag:**

> „Die automatische Verarbeitung für das Projekt „<Name>“ ist seit mindestens fünf Minuten wiederholt fehlgeschlagen und derzeit unterbrochen. Ihre Ereignisse sind sicher gespeichert und gehen nicht verloren; die Anwendung versucht weiterhin automatisch, die Verarbeitung fortzusetzen.  
> Öffnen Sie zuerst die Projektdetailansicht dieses Projekts und prüfen Sie den dort angezeigten Sessionfehler. Prüfen Sie danach unter „Einstellungen → Automatisierung → Aufgaben ausführen“, welches Orchestrierungs-Plugin ausgewählt ist, und ob die zugehörige Copilot- oder Devin-Installation auf diesem Rechner vorhanden und startbar ist. Bleibt die Meldung bestehen, sichern Sie das Anwendungsprotokoll und wenden Sie sich an den Support.“

Diese Fassung nennt einen konkreten Einstiegspunkt, benennt den Ort der Konfiguration und gibt einen realistischen Endpunkt für den Fall, dass die Selbsthilfe nicht reicht.

### 3. Mittel — „Verarbeitungsunterbrechung seit …“ bezeichnet nicht den Beginn der Unterbrechung

Die UI stellt die Meldung als „Verarbeitungsunterbrechung seit <Zeitpunkt>“ dar (`src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs:628-632`). Der gespeicherte Zeitpunkt ist jedoch der erste Sichtbarkeitszeitpunkt der Eskalation (`src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs:113-117`), nicht der tatsächliche Beginn der Verarbeitungsstörung. Wegen der produktiven Eskalationsschwelle von fünf Watchdog-Takten (`ProjectOrchestrationSessionManager.cs:79-84`) liegt der Fehlerbeginn typischerweise bereits mehrere Minuten vor diesem Zeitpunkt. Das kann Anwender irritieren, die den Zeitpunkt mit dem letzten erfolgreichen Ereignis vergleichen möchten.

Zusätzlich klingt „dauerhaft fehlgeschlagen“ endgültig, obwohl die Meldung gleichzeitig sagt, dass weiter automatisch versucht wird.

**Konkreter Formulierungsvorschlag für die Zeile:**

> „Verarbeitungsunterbrechung — erkannt seit <Zeitpunkt>: …“

und im Meldungstext:

> „… ist seit mindestens fünf Minuten wiederholt fehlgeschlagen …“

statt „seit mehreren Minuten dauerhaft fehlgeschlagen“.

### 4. Mittel — Die Eskalation ist am konsistenten, aber schwer auffindbaren Ort; es gibt keinen sichtbaren Einstiegspunkt

Die neue Zeile steht technisch konsistent zusammen mit Pull-Fehler und Quarantäne in `SmartOrchestrationRuntimeErrorText` (`SettingsViewModel.cs:609-633`) und wird in Rot im Smart-Orchestrierungsbereich angezeigt (`src/Softwareschmiede.App/Views/SettingsView.xaml:541-547`). Das passt zum bestehenden Diagnosemuster.

Aus Anwendersicht ist der Ort jedoch sehr tief versteckt: **Einstellungen → Automatisierung → aufklappbarer Bereich „Aufgaben ausführen“ → Smart-Orchestrierungsbereich**. Der Expander ist standardmäßig eingeklappt (`SettingsView.xaml:414-417`); sein Kopf zeigt nur „aktiviert (smart)“ (`SettingsViewModel.cs:901-904`) und keinen Warnhinweis. Eine dauerhafte Verarbeitungsunterbrechung bleibt deshalb leicht unbemerkt, obwohl sie geschäftlich relevant ist.

**Konkreter Vorschlag:** Der Expander-Kopf oder die Modus-Statuszeile sollte bei offener Eskalation eine kompakte Warnung tragen, z. B.:

> „aktiviert (smart) — Verarbeitungsunterbrechung“

Ergänzend wäre ein direkter Navigationshinweis in der Projektkachel hilfreich, etwa:

> „Dauerhafte Unterbrechung: Details in Einstellungen → Automatisierung → Aufgaben ausführen.“

### 5. Mittel — Die aktive Laufzeitwarnung kann durch eine ungespeicherte Modusauswahl verschwinden

`UpdateSmartOrchestrationRuntimeLines` blendet sämtliche Laufzeitdiagnosen aus, sobald `IsSmartOrchestrationSelected` falsch ist (`SettingsViewModel.cs:601-607`). Das ist die aktuell in der ComboBox gewählte, möglicherweise noch ungespeicherte Auswahl — nicht zwingend der wirksame gespeicherte Modus. Ein Anwender, der im smarten Modus eine aktive Unterbrechung sieht und probehalber „Klassische Überwachung“ auswählt, ohne zu speichern, verliert die Warnung sofort aus dem sichtbaren Bereich, obwohl die smarte Verarbeitung weiterhin läuft und weiterhin gestört ist. Beim Zurückschalten erscheint sie zwar wieder; in der Zwischenzeit entsteht aber ein falscher Eindruck von Gesundung oder bereits wirksamem Moduswechsel.

Das betrifft bestehende Diagnosezeilen ebenso, wird mit der neuen geschäftlich wichtigen Kontinuitätsmeldung aber relevanter.

**Konkreter Vorschlag:** Laufzeitdiagnosen sollten am persistierten wirksamen Modus (`_persistedProcessingMode`) hängen oder als eigener, klar bezeichneter Abschnitt „Aktuell wirksame Laufzeitdiagnose“ außerhalb des reinen Auswahlentwurfs stehen. Falls das bewusste Entwurfsverhalten ist, sollte beim Ausblenden wenigstens ein Hinweis stehen:

> „Die angezeigte Konfiguration ist noch nicht gespeichert; die aktuell wirksame smarte Verarbeitung besitzt weiterhin eine offene Störung.“

### 6. Mittel — Die Hilfe beschreibt Pause/Watchdog nicht konsistent zur Implementierung

Die Grenzübersicht behauptet: „Wiederbelebung nur für aktivierte, nicht pausierte Projekte mit durablem Bestand“ (`docs/help/projekte/orchestrierung-betrieb.md:51`). Implementiert ist die Pause aber keine Barriere für den Sessionstart: `EnsureSessionAsync` läuft vor der Pausenprüfung (`ProjectOrchestrationSessionHost.cs:594`, `:681-688`). Damit kann eine pausierte Verarbeitung weiterhin Agentenstarts auslösen oder fehlschlagende Startversuche wiederholen. Das ist nicht nur eine Dokumentationsungenauigkeit, sondern auch die Ursache von Befund 1.

**Konkreter Vorschlag:** Entweder Implementierung und Text auf das erwartbare Verhalten bringen — „pausiert heißt: keine neuen automatischen Sessionstarts“ — oder die Hilfe ehrlich korrigieren. Bevorzugte anwenderverständliche Fassung nach einer Verhaltenskorrektur:

> „Eine Pause hält auch automatische Wiederbelebungs- und Sessionstartversuche an. Bereits gespeicherte Ereignisse bleiben erhalten und werden nach dem Ende der Pause fortgesetzt.“

### 7. Mittel — Die Dokumentation beschreibt die 20-Minuten-Kappe ungenau als fehlenden „Turn-Fortschritt“

Hilfe und Release Notes sprechen von „20 Minuten ohne Turn-Fortschritt“ (`docs/help/projekte/orchestrierung-betrieb.md:20`, `:51`; `docs/RELEASE_NOTES.md:28`). Die Implementierung misst jedoch keinen Fortschritt innerhalb des Turns, sondern ausschließlich die verstrichene Zeit seit Turnbeginn (`ProjectOrchestrationSessionManager.cs:899-905`). Auch ein Turn, der weiterhin Ausgaben erzeugt, aber sein Ende nicht quittiert, wird nach der harten Kappe behandelt. „Ohne Fortschritt“ verspricht daher eine intelligentere Erkennung, als tatsächlich vorhanden ist.

**Konkreter Formulierungsvorschlag:**

> „Endet ein Verarbeitungslauf auch 20 Minuten nach seinem Beginn nicht quittiert, wird er als blockiert behandelt und kontrolliert neu gestartet.“

Diese Formulierung ist fachlich korrekt und vermeidet gleichzeitig den Begriff „Turn-Fortschritt“.

### 8. Niedrig — „Laufende Turns werden niemals hart abgebrochen“ wirkt im neuen Gesamtverhalten widersprüchlich

Die Hilfe sagt im Zusammenhang des Projektschalters: „Laufende Turns werden niemals hart abgebrochen“ (`docs/help/projekte/orchestrierung-betrieb.md:16`). Wenige Absätze später wird genau beschrieben, dass Turn-Timeout und Watchdog blockierte Turns kontrolliert beenden bzw. abbrechen (`:18-20`). Ähnlich steht in den Release Notes zunächst, laufende Verarbeitungsschritte würden niemals erzwungen abgebrochen (`docs/RELEASE_NOTES.md:21`), kurz darauf bricht der Watchdog turn-blockierte Hosts „forcefully“ ab (`:28`). Gemeint ist vermutlich: Das bloße Deaktivieren oder Pausieren bricht einen gesunden laufenden Turn nicht sofort ab. Ohne diese Einschränkung lesen sich die Aussagen als Widerspruch.

**Konkreter Formulierungsvorschlag:**

> „Das Ausschalten oder Pausieren selbst bricht einen bereits laufenden Verarbeitungsschritt nicht ab. Unabhängig davon kann die Schutzüberwachung einen nachweislich blockierten Verarbeitungsschritt nach Ablauf der festen Frist kontrolliert beenden.“

### 9. Niedrig — Die Eskalationsmeldung vermeidet „Host“, „Turn“ und „Watchdog“, verwendet aber weiterhin unübersetztes Fachjargon; die Hilfe ist sehr dicht

Positiv ist: Die eigentliche Eskalationsmeldung verwendet weder „Watchdog“ noch „Turn“ noch „Host“. Für Laien problematisch bleiben aber:

- „durable“ — ein englisch-technischer Begriff mitten in einer deutschen Anwenderbotschaft (`ProjectOrchestrationSessionManager.cs:1010`),
- „Agenten-Plugin/CLI“ — vermischt Produktbestandteil, externe Installation und technische Schnittstelle,
- „Wiederbelebung“ — verständlich bildlich, aber ungenau; es geht um automatische Fortsetzung der Verarbeitung.

Die Hilfeseite ist zusätzlich sehr stark technisch verdichtet: „Agenten-Turn“, „Host“, „Watchdog“, „quittiertes Turn-Ende“, „durable vorgehaltene Arbeit“ treten ohne kurze Einordnung auf (`docs/help/projekte/orchestrierung-betrieb.md:18-20`). Die Zahlen selbst sind korrekt (10 Minuten, 60 Sekunden, 20 Minuten), aber für Endanwender nur schwer verwertbar.

**Konkrete Übersetzungsvorschläge:**

- „durable erhalten“ → „sicher gespeichert“
- „Watchdog“ → „Hintergrundprüfung“ oder „automatische Hintergrundüberwachung“
- „Turn“ → „Verarbeitungslauf“ oder „einzelner Verarbeitungsschritt“
- „Host“ → „projektbezogene Verarbeitung“ oder „Hintergrundverarbeitung des Projekts“
- „quittiertes Turn-Ende“ → „bestätigter Abschluss des Verarbeitungslaufs“

Beispiel für eine laienverständlichere Hilfe-Fassung des Watchdog-Abschnitts:

> „Eine automatische Hintergrundprüfung kontrolliert einmal pro Minute, ob gespeicherte Arbeit liegen geblieben ist. Bei Bedarf startet sie die projektbezogene Verarbeitung neu. Endet ein Verarbeitungslauf auch 20 Minuten nach Beginn nicht bestätigt, wird er kontrolliert neu gestartet. Bleibt die automatische Fortsetzung etwa fünf Minuten lang erfolglos, erscheint eine Meldung mit dem Projektnamen in den Einstellungen. Nach erfolgreicher Verarbeitung verschwindet die Meldung wieder.“

### 10. Niedrig — Die Eskalationsschwelle wird in der Anwenderdokumentation nur vage beschrieben

Die Implementierung eskaliert nach fünf aufeinanderfolgenden 60-Sekunden-Takten, also nach ungefähr fünf Minuten anhaltender Störung (`ProjectOrchestrationSessionManager.cs:79-84`). Die Hilfe sagt nur „mehrere aufeinanderfolgende erfolglose Wiederbelebungsversuche“ (`docs/help/projekte/orchestrierung-betrieb.md:20`), die Meldung selbst „seit mehreren Minuten“. Für die Erwartungsbildung wäre eine konkrete Größenordnung hilfreich, insbesondere weil Anwender sonst nicht einschätzen können, ob die Meldung frühzeitig oder erst sehr spät erscheint.

**Konkreter Formulierungsvorschlag:**

> „Bleibt die automatische Fortsetzung ungefähr fünf Minuten lang erfolglos, erscheint eine Meldung …“

## Positivbefunde

- **Projektbezug ist vorhanden:** Die Meldung benennt ein betroffenes Projekt namentlich und bei mehreren Projekten deren Namen (`ProjectOrchestrationSessionManager.cs:992-1008`). Das ist eine zentrale Voraussetzung für Verwertbarkeit.
- **Keine Panikmeldung:** Die Meldung sagt ausdrücklich, dass Ereignisse nicht verloren gehen und weiter automatisch versucht wird. Das verhindert unnötige manuelle Wiederholungen oder vorschnelle Eingriffe.
- **Keine technischen Überwachungsbegriffe in der Kernmeldung:** „Watchdog“, „Turn“ und „Host“ tauchen in der eigentlichen Eskalationsmeldung nicht auf. Die Meldung ist damit deutlich zugänglicher als die technische Dokumentation.
- **Die Löschung nach Gesundung ist fachlich vorgesehen und nachgewiesen:** Sobald kein Projekt mehr über der Eskalationsschwelle liegt, ruft die Auswertung `ClearHostContinuity` (`ProjectOrchestrationSessionManager.cs:982-989`); der Zustand ist unabhängig von Pull-Fehlern und Quarantäne (`SmartOrchestrationRuntimeStatus.cs:121-134`). Der automatisierte Test wartet die erfolgreiche Verarbeitung ab und prüft anschließend explizit, dass `HasHostContinuity` wieder falsch ist (`src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationHostContinuityTests.cs:221-231`). Im normalen Lauf ohne Neustart gibt es daher keinen Hinweis auf eine dauerhafte „Geister-Meldung“; allenfalls kann die Anzeige bis zum nächsten Watchdog-Takt bestehen bleiben.
- **Die Diagnosezeilen sind untereinander konsistent:** Pull-/Verbindungsfehler, Quarantäne und Verarbeitungsunterbrechung werden als unabhängige Zeilen gemeinsam geführt und verdecken sich nicht (`SettingsViewModel.cs:609-633`). Die neue Zeile folgt damit dem bestehenden Diagnosemuster.
- **Die zentralen Zeitwerte sind konsistent implementiert:** produktive Turn-Frist 10 Minuten (`src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:58-62`), Watchdog-Takt 60 Sekunden (`ProjectOrchestrationSessionManager.cs:75-84`), harte Kappe als Faktor zwei der Turn-Frist, also produktiv 20 Minuten (`ProjectOrchestrationSessionManager.cs:99-103`, `:887-907`). Hilfe, README und Release Notes nennen diese Größen grundsätzlich korrekt.
- **Die Release Notes beschreiben das Selbstheilungsversprechen nachvollziehbar:** Sie erklären den ursprünglichen 19-Minuten-Schaden, die kontrollierte Wiederzustellung mit Unsicherheitshinweis und die Tatsache, dass deaktivierte Projekte nicht geweckt werden (`docs/RELEASE_NOTES.md:28`).
