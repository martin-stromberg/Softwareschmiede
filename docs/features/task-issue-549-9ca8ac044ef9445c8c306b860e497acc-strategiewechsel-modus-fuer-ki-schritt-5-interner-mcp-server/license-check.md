# Lizenzprüfung – Schritt 5 (Interner MCP-Server)

## Ergebnis: Keine neuen externen Abhängigkeiten

- Kein neues NuGet-Paket, keine neue externe Bibliothek, kein kopieter Fremdcode.
- Der MCP-Server nutzt ausschließlich .NET-Bordmittel (`System.Net.HttpListener`,
  `System.Text.Json`, `System.Security.Cryptography`) — bewusst kein ASP.NET und kein
  externes MCP-SDK, damit die Lizenzlage unverändert bleibt und keine transitive
  Abhängigkeit in den Loopback-Pfad gelangt.
- JSON-RPC-/MCP-Protokollimplementierung ist eine eigene, schlanke Implementierung nach
  den öffentlich dokumentierten Protokollformen (keine Quellcodeübernahme).

Die Lizenzlage des Repositories ist damit unverändert.
