# Enums

## `OrchestrationMcpDiscoverBehavior`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationMcpTestServer.cs` (Zeilen 22–32)

| Wert | Bedeutung |
|------|-----------|
| `Modern` | Moderne, vollständig unterstützte Discover-Antwort (`supportedVersions` = `2026-07-28`) |
| `UnsupportedVersion` | Discover wird beantwortet, aber ohne die von der CLI erwartete moderne Protokollversion (`1999-01-01`) |
| `MethodNotFound` | Discover wird als unbekannte Methode mit JSON-RPC-Fehler `-32601` abgelehnt |

Verwendung: Der `DevinOrchestrationCertifier` instanziiert den Kontrollserver fest mit `OrchestrationMcpDiscoverBehavior.Modern` (Zeilen 123–124); die anderen Werte werden von Kompatibilitäts-/Infrastrukturtests genutzt. Der Certifier selbst wertet das Discover-Ergebnis der CLI nicht als eigenen Prüfpunkt aus — relevant ist nur, ob die CLI den Server kontaktiert.
