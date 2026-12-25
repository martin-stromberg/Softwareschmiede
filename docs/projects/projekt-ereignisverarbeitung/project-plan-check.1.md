# Projektplan-Prüfung: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Geprüfte Fassung: `project-plan.md` Stand 2026-12-25 einschließlich Schritt 13–18, abgeglichen gegen `requirement.md` einschließlich der Ergänzung vom 2026-12-25, `inventory.md`, `inventory/chat-orchestrierungs-ui.md` sowie dem Ausführungsstand in `steps.md`.

## Ergebnis

**Status:** Projektplan lückenhaft

Die neue Ergänzungsanforderung FA-10 bis FA-17 ist in den Schritten 13–18 weitgehend vollständig, plausibel gegen die Bestandsaufnahme und mit konkreten Verifikationen abgedeckt. Der Plan bleibt dennoch lückenhaft, weil FA-8/AK-7 für die ersetzenden Chat-/Warteschlangen-Oberflächen kein Stitch-Redesign bzw. keine begründete Befreiung davon enthält und weil das Verhältnis der neuen, funktional in die Host-Persistenz eingreifenden Schritte zum noch offenen End-to-End-Schritt 9 widersprüchlich bzw. nicht entschieden ist.

## Abgleich Anforderung ↔ Entwicklungsschritte

| Anforderung / Akzeptanzkriterium | Zugeordnete Schritte | Bewertung |
|---|---|---|
| FA-1 / AK-1: zuverlässiger Eingang und Zwischenspeicherung im Status-Server | Schritt 2; Endnachweis in Schritt 9 | vollständig |
| FA-2 / AK-2: zuverlässiger Abruf durch die WPF-Anwendung | Schritt 3; Endnachweis in Schritt 9 | vollständig |
| FA-3 / AK-3: korrekte Projektzuordnung | Schritt 5; externer Gesamtnachweis in Schritt 9 | vollständig |
| FA-4 / AK-4 sowie DF-1 bis DF-4: generische Anweisung, Ergänzungsprompt/Skill als alleinige Verhaltensquelle | Schritt 6, Schritt 8, praktischer Nachweis in Schritt 9 | vollständig |
| FA-5 / AK-5: zusammengefasste Meldung aller vorliegenden Ereignisse | Schritt 7; Endnachweis in Schritt 9 | vollständig |
| FA-6 / AK-6: End-to-End-Nachweis im Sample-Calculator bis PR und Pre-Release | Schritt 9 | vollständig geplant, aber noch nicht ausgeführt |
| FA-7: per-Projekt-Schalter | Schritt 1; Schutz im Endnachweis Schritt 9 | vollständig |
| FA-8 / AK-7: Stitch-Redesign der Orchestrierungs-Oberflächen mit Endanwender-Abnahme | Schritt 10 für die überlebenden Oberflächen; Schritte 14/15/18 für Ersatz und Endabnahme | **lückenhaft:** Für die ersetzenden Projektchat- und Warteschlangen-Oberflächen fehlt trotz des ausdrücklichen Ergänzungsvermerks in `requirement.md` Zeile 123 ein Stitch-Redesign oder eine verbindliche, begründete Ausnahme. Schritt 18 prüft nur die Endanwender-Abnahme der umgesetzten Oberfläche, nicht einen Stitch-Entwurf bzw. dessen Abnahme. |
| FA-9 / AK-8: Event-Behandlungs-Skill im Nutzerinterview | Schritt 8 | vollständig |
| FA-10 + FA-11 / AK-9: aggregierter Orchestrierer-Chat in der Projektansicht, keine tokenweisen Rohfragmente | Schritt 13 (konsolidierte Persistenz), Schritt 14 (Chat-Oberfläche), Schritt 18 (Endabnahme) | vollständig |
| FA-12 / AK-10: jedes zugestellte Ereignis als Eintrag im Projektchat | Schritt 13 (kuratierte Ereignisdarstellung), Schritt 14 (Anzeige), Schritt 18 (Abnahme) | vollständig |
| FA-13 / AK-11: einheitliche Aufgabenliste und unveränderte Aufgabenfunktionsweise | Schritt 17, Schritt 18 | vollständig; der geplante Verifikations-/Feinschliffansatz passt zur Bestandsaufnahme, wonach einheitliche Listung weitgehend Ist-Zustand ist (`inventory/chat-orchestrierungs-ui.md` Zeilen 33–40) |
| FA-14 / AK-12: Zwischenprompt-Eingabe, sichtbare und einzeln löschbare Prompt-Warteschlange bei technisch nötiger Vorhaltung | Schritt 14 (Eingabe/FIFO-Grundsatz), Schritt 15 (Warteschlange und Löschung), Schritt 18 (Abnahme) | vollständig; die Pflicht-Warteschlange ist durch die ACP-Turn-Serialisierung plausibel begründet |
| FA-15 / AK-13: sichtbare, chatartige Ereignis-Warteschlange mit Unterscheidung aktuell/anhängig | Schritt 13 (kuratierte, geheimnisfreie Anzeigezeile), Schritt 15 (Listenabfrage und Darstellung), Schritt 18 (Abnahme) | vollständig |
| FA-16 / AK-14: Audit nicht mehr präsent, aber vollständig über das Menü erreichbar | Schritt 16, Schritt 18 | vollständig |
| FA-17 / AK-15: Schritt-10-Timeline entfernt und durch Aufgaben-Chat plus Warteschlange ersetzt; Endanwender-Abnahme | Schritt 14 (Timeline-Ersetzung), Schritt 15 (Warteschlangenbereich), Schritt 18 (konkrete Endanwender-Abnahme) | inhaltlich vollständig; die Abhängigkeit zur offenen Schritt-9-Nachweisführung ist jedoch ungeklärt (siehe Abhängigkeitsprüfung) |

**Nicht-Ziele:** In den Schritten 13–18 wurde kein Verstoß gegen die Nicht-Ziele festgestellt. Der Umbau bleibt auf Projektansicht/Orchestrierungs-Oberflächen begrenzt, die Aufgabenansicht wird in Schritt 17 ausdrücklich nicht neu gebaut, die Audit-Fachlogik/Datenerfassung bleibt in Schritt 16 unverändert, und die Mehr-Sessions-Fähigkeit wird nicht implementiert, sondern nur nicht verbaut (`project-plan.md` Zeilen 98–100). Der Ersetzungsumfang der Schritt-10-Timeline ist in Vorgehensentscheidung 14 und Schritt 14 sauber gegen Ribbon, Theme, Refresh, Status-/Pause-/Prompt-Editor-Kacheln sowie die Redesigns von `ScmEventQueueView` und `SettingsView` abgegrenzt.

## Abhängigkeitsprüfung

- **Formale Konsistenz:** Alle in den Schrittdefinitionen genannten Abhängigkeiten verweisen auf früher nummerierte, existierende Schritte; es wurden keine Zyklen gefunden. Die Übersichtstabelle (`project-plan.md` Zeilen 519–524) stimmt mit den Schrittdefinitionen überein: 13 ← 7/12, 14 ← 13, 15 ← 13/14, 16 ← 14, 17 ← 6, 18 ← 14/15/16/17.
- **Fachlich begründbare Kernkette:** Die neue Kette ist grundsätzlich plausibel: erst konsolidierte Transkript-/Ereignisdaten (13), dann Projektchat (14), dann Warteschlangen bzw. Audit-Verlagerung (15/16), schließlich Endanwender-Abnahme (18). Schritt 17 kann weitgehend parallel laufen, weil die einheitliche Aufgabenlistung nach der Bestandsaufnahme bereits überwiegend besteht.
- **Unaufgelöster Widerspruch zu Schritt 9:** Die ältere Reihenfolge-Logik sagt weiterhin, Schritt 9 sei „zwingend letzter funktionaler Schritt“ und nur noch Schritt 10 folge danach (`project-plan.md` Zeile 71); für Schritt 10 wird zusätzlich begründet, die End-to-End-Nachweisführung solle nicht auf einem sich bewegenden UI-Ziel laufen (Zeile 72). Die neue Abhängigkeitskette erlaubt aber Schritt 13 bereits aus `{7,12}` ohne Schritt 9 (Zeile 528 bzw. Schrittdefinition Zeile 374). Das ist nicht nur kosmetisch: Schritt 13 ändert den Host-Persistenzpfad, Live-Persistenz, Recovery- und Transkriptverhalten (Zeilen 355–363) und kann damit die zu nachweisende Verarbeitungskette erneut verändern. Gleichzeitig ist Schritt 9 in `steps.md` Zeile 15 weiterhin „Offen/ungeprüft“. Der Plan entscheidet nicht ausdrücklich, ob die Chat-Umstellung bewusst vor dem End-to-End-Nachweis erfolgen darf und wie dann die Nachweisintegrität erhalten bleibt, oder ob Schritt 9 bzw. ein erneuter Nachweis Abhängigkeit werden muss.
- **Schritt 10:** Die Abhängigkeit Schritt 10 ← 9 ist formal konsistent, steht aber in auffälligem Kontrast zum realen Ausführungsstand (`steps.md` Zeilen 15 und 17: Schritt 9 offen, Schritt 10 in Nacharbeit). Für die neuen Schritte erklärt Schritt 14 zwar nachvollziehbar, warum keine formale Abhängigkeit vom abgenommenen alten Schritt 10 besteht (`project-plan.md` Zeile 387); die dadurch entstehende Abweichung von der ursprünglichen Sequenzierungslogik wird jedoch nicht allgemein aufgelöst.
- **Nebenbefund ohne Lückencharakter:** Schritt 16 hängt nur von 14 ab, obwohl sein AK 4 den nach Schritt 15 zusätzlich vorhandenen Warteschlangenbereich berücksichtigt. Das ist wegen der bedingten Formulierung noch konsistent, erhöht aber das Integrationsrisiko bei paralleler Umsetzung von 15 und 16.

## Verifizierbarkeitsprüfung

| Schritt | Befund |
|---|---|
| 13 | Alle sechs Akzeptanzkriterien sind `[lokal verifizierbar]`, einschließlich Negativnachweis tokenweiser Fragmente, Korrelationen, Live-Persistenz, Recovery, Geheimnisfreiheit und Altbestandsaufbereitung. |
| 14 | Alle sechs Akzeptanzkriterien sind `[lokal verifizierbar]`, einschließlich Wiederverwendungsnachweis ohne Parallelimplementierung, Timeline-Entfernung, FIFO-only-Eingabe, Lokalisierung und Theme-Prüfung. |
| 15 | Alle sieben Akzeptanzkriterien sind `[lokal verifizierbar]`, einschließlich Löschverhalten, Zustellungs-/Lösch-Wettlauf, Pending/Processing-Unterscheidung, Geheimnisfreiheit und Regressionsschutz für Batching/Dedupe/Sequenz. |
| 16 | Alle fünf Akzeptanzkriterien sind `[lokal verifizierbar]`, einschließlich Entfernen der Inline-Audit-Liste, Menüaufruf, unveränderte Audit-Inhalte und resx-Abdeckung. |
| 17 | Alle fünf Akzeptanzkriterien sind `[lokal verifizierbar]`; der Ansatz als Verifikations- und Feinschliffschritt ist wegen des bereits einheitlichen Datenmodells plausibel. |
| 18 | AK 1 ist lokal nachweisbar; AK 2–4 sind externe Verifikationen mit konkretem Ort (nutzbare Installation des Endanwenders), konkretem Verfahren (dokumentierter Walkthrough mit sechs vorgegebenen Szenarien), Iterationsregel bei Mängeln und explizitem Abnahme-Gate. |

**Bewertung des AK-15-Gates:** Das externe Gate in Schritt 18 ist konkret genug. Es verlangt eine tatsächlich bedienbare Installation, verbietet faktisch eine Abnahme an Screenshots oder Agentenberichten, benennt sechs prüfbare Szenarien und verlangt ausdrückliche Endanwender-Abnahme inklusive Nachabnahme eingearbeiteter Mängel. Damit ist die präzise Eskalation bzw. der konkrete externe Verifikationsschritt vorhanden.

Kein in den Schritten 13–18 vorhandenes Muss-Akzeptanzkriterium ist ganz ohne lokale Nachweismöglichkeit oder ohne konkreten externen Verifikationsschritt. Die entscheidende Verifizierungslücke liegt nicht in einem falsch etikettierten Kriterium, sondern in der fehlenden Planabdeckung von FA-8/AK-7 für die Ersatzoberflächen.

## Fehlende oder unvollständige Punkte

1. **FA-8/AK-7 ist für die Ersatzoberflächen nicht vollständig abgedeckt.** `requirement.md` Zeile 123 bestimmt ausdrücklich, dass das Stitch-Redesign für die „verbleibenden bzw. ersetzenden Oberflächen“ gilt. Der Plan begrenzt Schritt 10 nach dem Timeline-Wegfall auf die überlebenden Oberflächen (`project-plan.md` Zeile 331), enthält aber in den Schritten 14 und 15 keinen Stitch-Entwurf, kein Stitch-Design-Gate und keine Klarstellung, warum die verbindliche Wiederverwendung der vorhandenen Aufgaben-Chat-Oberfläche diese Anforderung ersetzt oder erfüllt. Schritt 18 ist eine Endabnahme der implementierten Oberfläche, jedoch kein Nachweis „mit Google Stitch entworfen“. Damit fehlt eine Muss-Abdeckung.
2. **Das Verhältnis der Schritte 13–18 zum offenen End-to-End-Schritt 9 ist nicht entschieden.** Die alte Sequenzierungslogik und die neue Abhängigkeitskette widersprechen sich; insbesondere Schritt 13 ist funktional tiefgreifender als eine reine UI-Nacharbeit. Ob die Chat-Umstellung vor Schritt 9 erfolgen darf, ob sie Schritt-9-Nachweise invalidiert oder ob Teile von Schritt 9 nach ihr wiederholt werden müssen, ist im Plan nicht festgelegt.
3. **Der re-scopete Restumfang von Schritt 10 ist nicht vollständig akzeptanzkriterien-scharf.** Der Aktualisierungsvermerk setzt die alten Kriterien nur „im Timeline-Anteil“ außer Kraft (`project-plan.md` Zeile 331). AK 1–3 und 6 sind jedoch oberflächenübergreifend formuliert und trennen nicht eindeutig zwischen Timeline, nicht timeline-spezifischer Projektansicht und den neuen Ersatzoberflächen. Da Schritt 10 laut `steps.md` Zeile 17 noch „In Nacharbeit“ ist, bleibt für die Restnacharbeit nicht völlig eindeutig, welche Projektansichts-Anteile noch Schritt-10-Abnahmegegenstand sind und welche ausschließlich den Schritten 13–18 gehören. Diese Unschärfe ist insbesondere wegen Punkt 1 relevant.

## Hinweise

- Die zentralen Leitplanken der Ergänzung sind im Plan erkennbar verankert: Transkript-Konsolidierung im Host-Persistenzpfad statt nur in der Anzeige (`project-plan.md` Zeilen 78–80 und Schritt 13), verbindliche Wiederverwendung/Adapter-Abstraktion statt zweiter Chat-Implementierung (Zeilen 82–84 und Schritt 14) sowie Warteschlangen als Pflicht mit geheimnisfreier Ereignisanzeige (Zeilen 86–88 und Schritt 15).
- Die Scope-Grenzen zwischen Schritt 13 (Daten-/Persistenzgrundlage), Schritt 14 (Projektchat und Timeline-Ersetzung), Schritt 15 (Warteschlangen), Schritt 16 (Audit-Präsentation) und Schritt 17 (Bestandsverifikation der Aufgabenwelt) sind fachlich überwiegend klar und nicht doppelt besetzt.
- Die Bestandsaufnahme wird plausibel verwertet: harte `IAcpSession`-Kopplung der bestehenden Chat-Oberfläche, protokollbedingte FIFO-Notwendigkeit, fehlende Löschmöglichkeit, fehlende listenfähige Ereignisabfrage und Persistenzursache der Fragmentierung sind jeweils in passende Schritte übersetzt.
- Schritt 13 AK 3 verlangt Lesbarkeit „in der Projektansicht“, obwohl die neue Projektchat-Oberfläche erst in Schritt 14 entsteht. Das ist noch als Verifikation über die bis dahin vorhandene Anzeige bzw. eine Testintegration interpretierbar, sollte aber im Lifecycle nicht als schon fertige Chat-UI missverstanden werden.
- Die Mehr-Sessions-Anforderung vom 2026-12-22 ist zulässigerweise nicht Teil der Schritte 13–18; der Plan verhindert wenigstens Daten-/UI-Strukturen, die eine spätere Zwecksession-Darstellung unmöglich machen würden.
