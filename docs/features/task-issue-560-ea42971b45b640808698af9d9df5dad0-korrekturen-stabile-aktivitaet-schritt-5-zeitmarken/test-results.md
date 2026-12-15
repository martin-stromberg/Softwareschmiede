# Testergebnisse – Schritt 5: Zeitmarken

**Status: Keine Fehler**

## Testlanes

| Lane | Ergebnis |
|---|---|
| Vollständiger Build `dotnet build Softwareschmiede.slnx --no-incremental -v:minimal` vor dem finalen Testlauf | **erfolgreich, 0 Warnungen, 0 Fehler** (17 s) |
| Stabile Lane `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" -v:minimal` | **3531 erfolgreich / 0 fehlgeschlagen / 3 plattformbedingt übersprungen**, Gesamt 3534, Dauer 4 m 39 s |
| Konsolidierter FlaUI-E2E `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~E2E_AcpSessionMode"` | **1 erfolgreich / 0 fehlgeschlagen**, Dauer ca. 2 m 16 s |
| Fokussierte neue/geänderte Unit-/Control-Tests während der Implementierung | **44 erfolgreich / 0 fehlgeschlagen**; anschließend durch die stabile Gesamtlane erneut eingeschlossen |
| `dotnet format Softwareschmiede.slnx --verify-no-changes --no-restore` | **sauber, Exit 0** |

## Neue bzw. erweiterte automatisierte Nachweise

| Bereich | Nachweis |
|---|---|
| `AcpSessionViewModelTests` | Minutenlogik über alle sichtbaren Ereignisarten, genau eine Marke je Minute, keine zusätzliche Marke bei schnellen Ausgaben, lokale Zeitzonen-Umrechnung aus UTC-Ereigniszeit, Datum bei Verlaufsbeginn/Datumswechsel, Automation-Name `Ausgaben um HH:mm` |
| `AcpSessionViewModelTests` Streaming | Chunks derselben Minute werden weiterhin zusammengeführt; an der Minutengrenze bricht das Merging, sodass genau eine neue Marke zwischen den Textteilen steht |
| `AcpSessionViewModelTests` Tool-Updates | Marke plus Endposition in unmarkierter Minute, Endposition ohne neue Marke in bereits markierter Minute, mehrere Karten/Updates strikt in Sequenzreihenfolge, höchstens eine Marke je Minute, niemals mehr als eine Karte je `ToolCallId` |
| `AcpSessionViewModelTests` Hydratisierung | Live erzeugter Verlauf und Neuhydratisierung desselben Ereignisstroms sind positions- und inhaltsidentisch; Sequenz-Dedup bleibt stabil |
| `AcpSessionViewModelTests` Randfall | Die verwaiste Zeitmarke bleibt bei einer als einzige Ausgabe ihrer Ursprungsminute abgezogenen Tool-Karte explizit akzeptiert und unverändert erhalten |
| `AcpSessionControlTests` | Neuer Eintragstyp, TemplateSelector-Zuordnung, dezente Theme-Ressourcen, `AutomationId=AcpTimeMarker` und gebundener `AutomationProperties.Name` |
| `E2E_AcpSessionMode` | Sichtbare Zeitmarke in der echten WPF-App, Automation-Nachweis, identische Verlaufschronologie vor/nach Control-Neubindung, realer `tool_call`/`tool_call_update`-Pfad des Testservers sowie unveränderte Prompt-, Berechtigungs-, Theme- und Startfehlerflüsse |

## Reale End-to-End-Abnahme

**Bestanden.** Der reale konsolidierte FlaUI-Lauf startete die Anwendung, legte eine Aufgabe mit dem ACP-Testserver an und spielte den Benutzerfluss vom Agentenstart über sichtbare Ausgaben, Werkzeugstatus, Berechtigungsantwort, eigenen Prompt, Theme-Wechsel und UI-Neuanbindung bis zum kontrollierten Ende durch.

Für Schritt 5 wurde dabei konkret geprüft:

1. Eine `AcpTimeMarker`-Zeile ist im sichtbaren Verlauf vorhanden und trägt den Automation-Namen im Muster `Ausgaben um HH:mm`.
2. Nach dem Entfernen und erneuten Einsetzen desselben Controls in das Panel — derselbe Hydratisierungsweg wie bei einer Reattach-/Neuanbindungssituation — ist die per UIA ausgelesene Eintragschronologie (ausgewertet über die relevanten Automation-Namen) exakt identisch. Damit stehen Zeitmarken und die Tool-Karte nach der Neuanbindung positionsidentisch zu vorher; der E2E ist ein brauchbarer Reattach-/Positionsidentitätsnachweis.
3. Der Testserver erzeugt real `tool_call` gefolgt von `tool_call_update`; der anschließende Verlauf enthält genau eine fortgeschriebene Tool-Zeile dieser `ToolCallId` mit dem Abschlussstatus. Da der Testserver zwischen `tool_call` und `tool_call_update` keine weitere sichtbare Verlaufsausgabe erzeugt, sehen In-place-Update und Endverschiebung im beobachteten Verlauf identisch aus — der E2E beweist daher die Endverschiebung nicht eigenständig. Die verbindliche Bewegungs-/Sequenzprüfung (Verschiebung ans chronologische Ende, Sequenzreihenfolge mehrerer Karten derselben Minute, höchstens eine Marke je Minute) erfolgt durch die entscheidungskräftigen Unit-Tests in `AcpSessionViewModelTests` (siehe Tabelle oben).
4. Die bestehenden Benutzerflüsse Prompt-Leerung, Busy-Rückmeldung, Berechtigungskarte, Theme-Darstellung und ACP-Startfehler bleiben bestehen.

## Abnahme-Screenshots

Alle vom Lauf erzeugten bzw. aktualisierten Screenshots liegen im Feature-Verzeichnis unter `evidence/`:

- `evidence/07c-acp-startfehler-behoben.png`
- `evidence/10-acp-eintragssymbole-dark.png`
- `evidence/11-acp-toolstatusfarben-dark.png`
- `evidence/12-acp-eintragssymbole-light.png`
- `evidence/13-acp-toolstatusfarben-light.png`
- `evidence/19-acp-prompt-leerung-sofort-leer.png`
- `evidence/20-acp-prompt-leerung-waehrend-busy.png`
- `evidence/21-acp-zeitmarken-dark.png`
- `evidence/22-acp-zeitmarken-light.png`

## Sichtprüfung der Abnahme-Screenshots

**Bestanden.** Jeder der neun Screenshots wurde einzeln geöffnet und auf Layout-Defekte geprüft. Zusammenfassung:

- `21`/`22`: Zeitmarke in dunklem und hellem Theme dezent, aber lesbar; Datum/Uhrzeit vollständig, Linien nicht dominant, kein Clipping, keine Überlappung mit Plan-/Tool-/Prompt-Einträgen.
- `10`–`13`: Eintragsart-Symbole und Erfolgs-/Fehlerstatus in beiden Themes ausreichend kontrastreich; Karten- und Zeilengeometrie unverändert korrekt.
- `19`/`20`: Prompt-Eingabe, Busy-Hinweis und Berechtigungskarte vollständig sichtbar; keine Textabschnitte oder Überläufe.
- `07c`: ACP-Startfehlerbanner vollständig lesbar und innerhalb der Fenstergrenzen.

Die detaillierte Einzelbewertung steht in `review-usability.md`. Es wurden keine abgeschnittenen Texte/Icons, falschen Breiten, Überläufe oder unleserlichen Theme-Kombinationen festgestellt.

## Fehlgeschlagene Tests

Keine.

## Hinweise zur Ausführungsumgebung

- `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` war nur für die automatisierte Sandbox-Ausführung gesetzt; dadurch sind die drei plattformbedingten Auslassungen ehrlich als `Skipped` sichtbar.
- Es wurde kein temporärer Fokus-Runner oder sonstiger kurzfristiger Testhilfs-Einstieg in die endgültigen Testdateien übernommen.
