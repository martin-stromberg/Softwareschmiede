# Consumer-, Token- und Sequenzdesign

## Consumer-Trennung

Consumer-Arten: `Classic` und `SmartOrchestration` im geteilten Pull-Vertrag.

- Relay-Tokens erhalten eine persistente Consumer-Art. Bestehende Tokens werden zerstörungsfrei als `Classic` migriert.
- Die Admin-Verwaltung erzeugt klassische oder smarte Token und zeigt die Art nachvollziehbar an.
- `/pending` akzeptiert optional `consumerKind`. Fehlende Deklaration bedeutet aus Mischstandsgründen `Classic`; ein smartes Token ohne explizite smarte Deklaration wird abgelehnt. Unbekannte/veraltete Werte werden mit HTTP 400 abgelehnt. Ein Token einer anderen Art wird mit HTTP 400 abgelehnt.
- Claim/Release/Completion tragen optional dasselbe Feld. Fehlende Deklaration bedeutet wieder `Classic`. Aufträge fremder Consumer-Arten werden wie nicht vorhanden behandelt (HTTP 404 bzw. keine Auflistung), damit klassische und smarte Instanzen disjunkte Auftragsmengen besitzen.
- Neue Work-Orders werden je aktiver Consumer-Token-Art als eigenständige Transportaufträge erzeugt. Existiert kein aktives Token, bleibt aus Kompatibilitätsgründen der klassische Strom aktiv. Dadurch kann keine Instanz einem anderen Verarbeitungsmodus „denselben“ Auftrag wegnehmen; beide Ströme sind getrennte Transporteinheiten und deduplizieren jeweils webhook-/reconciliation-identisch in sich.

## Monotone Sequenz

Der logische Ereignisstrom ist `ConsumerKind + ProviderInstallationKey + Host + RepositoryId`. Die Consumer-Art gehört bewusst dazu, weil klassische und smarte Transportströme getrennte Fortschrittsmarken besitzen.

- Persistente Tabelle `ScmWorkOrderEventStreams` mit `StreamKey` und `LastSequence`.
- Neue Aufträge erhalten ihre Sequenz atomar per SQLite-Upsert (`INSERT ... ON CONFLICT ... DO UPDATE ... RETURNING`) innerhalb derselben Transaktion wie die Auftragsanlage.
- `ServerSequence` ist positiv, strikt monoton und eindeutig je Stream; Lücken sind zulässig und unschädlich. Die fachliche Ordnung innerhalb eines Streams folgt der Vergabe, nicht `CreatedUtc`.
- Bestehende Aufträge werden bei der Migration je Stream in `CreatedUtc`-/`Id`-Reihenfolge numeriert.
- Der Pull-Vertrag liefert `ServerSequence` und `ConsumerKind` sowohl auf Work-Order-Ebene als auch im eingebetteten normalisierten Ereignis aus. Der Dedup-Schlüssel bleibt ein eigenes Konzept; für smarte Transportduplikate wird er consumerbasiert namespacet, klassische Schlüssel bleiben unverändert.
- Diese Sequenz ist ausschließlich Transport-/Moduswechsel-Marke. Sie wird in Schritt 4 nur als Herkunftskorrelation gespeichert; die app-lokale MCP-Zustellsequenz bleibt eine eigene, spätere Vergabe.
