# Plan-Check — Schritt 6 Prompt-Vertrag

**Status:** Plan vollständig  
Prüfdatum: 2026-01-06  
Geprüfte Eingaben: `requirement.md`, `inventory.md`, `inventory/`, `plan.md`

Hinweis: Dieser Plan-Check wurde in der Subagentenumgebung unmittelbar erstellt, weil kein weiterer Subagenten-Spawn verfügbar ist. Er ist daher nicht als unabhängiges Review zu werten; die unabhängige Prüfung orchestriert der Hauptagent.

## Abdeckung der Akzeptanzkriterien

| AK | Abdeckung im Plan | Bewertung |
|----|-------------------|-----------|
| AK1 generischer Systemprompt | Schritt 1 und Architekturentscheidung A1; negative Tests auf „Deine Aufgabe“/Ereignis-Verhaltenspolitik | vollständig |
| AK2 verankerter Ergänzungsprompt | Session-Systemprompt für Backend/Profil, Initialprompt-Verstärkung und Batch-Wiederholung aus demselben Snapshot; Restart/Rebuild-Pfad explizit | vollständig |
| AK3 Skill-Brücke | feste kanonische Ablage, Kopie in beide plugin-spezifischen Homes, keine MCP-Änderung, Scanner-Negativtest, Dokumentation | vollständig; reale CLI-Entdeckbarkeit bleibt zulässiger externer Ergänzungsnachweis |
| AK4 Regelwerkpflicht | Service-Verweigerung bei Projektaktivierung und Laufzeitblockade für Bestandsprojekte, handlungsleitende deutsche Befunde | vollständig |
| AK5 Kennzeichnung | Bereichs- und alle fünf Feldüberschriften mit exaktem klassisch-Hinweis | vollständig |
| AK6 Regression/Negativscope | klassischer Pfad unverändert, kein Authoring, keine Worker-Brücke; Negativsuche gefordert | vollständig |
| AK7 Praxistest | AcpTestServer/Session-Harness mit beobachtbarem Befolgungstoken plus ehrlicher externer Restverifikation | vollständig im Rahmen lokaler Machbarkeit |

## Kreuzverhör des Plans

1. **Wiederaufnahme wirklich abgedeckt?** Ja. `session/load` und Neuaufbau durchlaufen beide `EnsureSessionAsync`; Layout-`CreateOrRefresh` schreibt Profil/Brücke erneut, bevor die Session geladen oder neu erzeugt wird. Der Plan beruht nicht auf der widerlegten „Prompt geht verloren“-Diagnose, sondern auf Verankerung.
2. **Wird prompt-only aufgeweicht?** Nein. Der Plan entfernt das Orchestrierungsregelwerk gerade im `userPromptOnly`-Modus aus Profil/Initialprompt. Das ist eine bewusste Änderung des heutigen Verhaltens, weil das Regelwerk typischerweise Ereignisverarbeitung beschreibt und der MCP-Sperre widersprechen könnte. Zwischenprompts selbst bleiben zustellbar.
3. **Ist das Regelwerk dadurch unangreifbar?** Nein, und das wird nicht behauptet. Es ist anwenderhoheitlich, aber der Injection-Schutz bleibt als höherpriorisierte Host-/Sicherheitsschicht beschrieben. Ereignisdaten bleiben frisch begrenzt. Das erfüllt die Sicherheitsinteraktion, ohne DF-3 zu verletzen: Die Hostschicht legt nicht fest, *wie* Ereignisse fachlich behandelt werden.
4. **Globaler Modus versus Projektaktivierung:** Der Plan trifft eine begründete Abgrenzung. Er blockiert die tatsächliche projektbezogene Bearbeitung und Laufzeit, statt den globalen Modus zirkulär zu sperren, obwohl projektbezogene Regelwerke erst danach komfortabel pflegbar sind. Diese Produktabgrenzung ist im Plan explizit und testbar. Sie ist nicht still entschieden.
5. **Kopie statt Symlink/Referenz:** Die Entscheidung ist begründet und nicht ungeklärt. Ein Symlink bietet ohnehin keine garantierte live-Neuindizierung durch die CLI und besitzt Windows-Rechte-/Reparse-Risiken; eine Referenz überwindet die Isolation nicht. Die Kopie ist reproduzierbar, privilegierungsfrei und sessionstabil. Das Update-Verhalten ist als bewusste Konsequenz dokumentiert.
6. **Skillname als feste Konvention:** Notwendig, damit nicht sämtliche privaten Benutzerinhalte gespiegelt werden. Die Anwendung erzeugt keinen Inhalt; sie erkennt nur den deklarierten Ordner. Das ist datenschutz- und sicherheitsrechtlich sauberer als ein Vollspiegel.
7. **Batchprompt-Tokenkosten:** Die Wiederholung ist ausdrückliche Anforderung. Durch Wegfall loser zusätzlicher Anhänge wird wenigstens keine unnötige Doppelstruktur erzeugt. Das Restrisiko ist benannt und akzeptabel.
8. **Klassischer Modus:** Es wird nur XAML-/Hinweistext geändert; `ScmPromptAppendix` und `ScmEventOrchestrator` bleiben unangetastet. Regressionstest ist vorgesehen.
9. **Persistenz/Enums/Backup:** Keine neuen Felder oder Enum-Mitglieder. Da keine Persistenzänderung geplant ist, entstehen keine Backup-/EnumCoverage-Arbeiten; Negativnachweise sind vorgesehen.
10. **UI-E2E:** Die UI-Änderung besteht aus Kennzeichnungstexten in einem bestehenden Einstellungsbereich. Der Plan nutzt bestehende ViewModel-/UI-nahe Tests statt künstlich zusätzlicher teurer FlaUI-Methoden und verlangt reale Abnahme. Das ist verhältnismäßig und widerspricht der E2E-Konsolidierungsregel nicht.

## Vollständigkeit der Akzeptanzszenarien

- Happy Path vom Anwender-Auslöser (Projektaktivierung/Ereignis) bis sichtbarer Wirkung (Profil, Brücke, Batchverarbeitung): vorhanden.
- Fehlende Objekte: Skill optional, Ergänzungsprompt blockierend — beide behandelt.
- Wiederaufnahme/Async: `session/load`, kontrollierter Neuaufbau, durable vorgehaltene Ereignisse und Zwischenprompt-Modus explizit behandelt.
- Klassischer Regressionspfad: eigenes Szenario vorhanden.

## Verbleibende Einschränkungen, die keine Planlücke sind

- Die endgültige praktische Entdeckung durch die reale CLI und der echte nutzereigene Skill sind nach dem Projektplan externe Ergänzungsverifikationen. Der lokale Teil muss ehrlich ausgewiesen werden und darf nicht als produktiver Nutzernachweis überhöht werden.
- Unabhängige Reviews stehen noch aus und werden vom Hauptagenten orchestriert.

## Urteil

Der Plan deckt die verbindliche Anforderung, die sieben Akzeptanzkriterien, die prompt-only-Interaktion, die Injection-Schutz-Interaktion, Negativscope und Testbedarf vollständig ab. Keine offenen Punkte.
