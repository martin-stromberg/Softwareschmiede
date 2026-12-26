# Inventory-Detail: Input der Schritt-9-Erprobung

Datum: 2026-12-26

## Beobachtungen

1. Roh- oder fragmentweise dargestellte ACP-Updates zerstören die Lesbarkeit eines Projektverlaufs.
2. Ein lange laufender oder hängender Turn ist für den Anwender sonst nicht von Inaktivität unterscheidbar.
3. Technische Batch-Prompts sind keine Endanwender-Chatbeiträge und können unerwünschte interne Details zeigen.

## Konsequenz für Schritt 14

- Der Projektchat darf nicht direkt rohe ACP-Update-Fragmente rendern; er nutzt die durable konsolidierte Quelle aus Schritt 13.
- Die Adapterlogik darf unabhängige durable Karten nicht erneut als Streaming-Chunks zusammenführen.
- Die wiederverwendete Arbeitsanzeige des Chat-Controls soll auch im Projektchat erscheinen, wenn der Host strukturiert einen unquittierten Turn meldet.
- Die auftragsfremde Stall-Ursachenbehebung (#603) bleibt zurückgestellt; sichtbar gemacht wird nur der tatsächliche Arbeitszustand.
