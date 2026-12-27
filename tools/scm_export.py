#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Export-Werkzeug für die SCM-Nutzdaten eines StatusServers (Schritt 0b).

Ruft die administrativen Export-Endpunkte ``/api/admin/scm-export/deliveries`` und
``/api/admin/scm-export/work-orders`` seitenweise ab (Keyset-Paginierung über ``afterId``)
und schreibt je Beleg eine eigene JSON-Datei:

    <ausgabe>/deliveries/<deliveryId>.json   (Metadaten + Base64-Rohpayload)
    <ausgabe>/workorders/<orderId>.json      (Auftragszeile inkl. eingebettetem Ereignis)

Der Export ist idempotent und fortsetzbar: Die zuletzt erreichte Fortsetzungsmarke je
Ressource liegt in ``<ausgabe>/_state.json``; ein erneuter Lauf setzt dort auf und
überschreibt gleichnamige Dateien inhaltsgleich (keine Duplikate).

Authentifizierung ausschließlich über das Admin-Maschinentoken (``McpAdmin:Token``)
als Bearer-Token. Parameter per Argument oder Umgebungsvariable:

    --base-url   / SCM_EXPORT_BASE_URL    z. B. http://127.0.0.1:5080
    --token      / SCM_EXPORT_TOKEN       das Admin-Maschinentoken
    --output-dir / SCM_EXPORT_DIR         Ausgabeverzeichnis
    --page-size                           Seitengröße (Server-Maximum 200)
    --since                               optionaler ISO-8601-Zeitpunkt (UTC), filtert serverseitig
"""

import argparse
import base64
import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request

# Verbindliche Trunkierungsgrenze des Servers (siehe GitHubWebhookPayloadLimits):
# größere Payloads liegen nur abgeschnitten vor und sind im Export als solche markiert.
TRUNCATION_LIMIT_BYTES = 256 * 1024


# Die Windows-Konsole der Ausführungsumgebung ist häufig cp1252 — Nicht-ASCII-Ausgaben
# der Werkzeuge dürfen daran nicht scheitern.
try:
    sys.stdout.reconfigure(errors="replace")
    sys.stderr.reconfigure(errors="replace")
except Exception:
    pass


def _sanitize_filename(value: str) -> str:
    """Begrenzt eine serverseitige Kennung auf dateisystemsichere Zeichen."""
    return "".join(c if c.isalnum() or c in "-_." else "_" for c in value)[:120]


class ExportClient:
    """Schlanker HTTP-Client für die Export-Endpunkte (stdlib-urllib, kein requests nötig)."""

    def __init__(self, base_url: str, token: str):
        self.base_url = base_url.rstrip("/")
        self.token = token

    def get_page(self, resource: str, after_id: int, page_size: int, since: str | None) -> dict:
        query = {"afterId": str(after_id), "pageSize": str(page_size)}
        if since:
            query["since"] = since
        url = f"{self.base_url}/api/admin/scm-export/{resource}?{urllib.parse.urlencode(query)}"
        request = urllib.request.Request(url, headers={
            "Authorization": f"Bearer {self.token}",
            "Accept": "application/json",
        })
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                return json.loads(response.read().decode("utf-8"))
        except urllib.error.HTTPError as error:
            if error.code == 401:
                raise SystemExit(
                    "FEHLER: Der Server hat den Export mit 401 (Unauthorized) abgelehnt — "
                    "das Admin-Token ist ungültig oder nicht konfiguriert (McpAdmin:Token).")
            raise SystemExit(f"FEHLER: HTTP {error.code} beim Abruf von {resource}: {error.reason}")
        except urllib.error.URLError as error:
            raise SystemExit(
                f"FEHLER: Der Server unter {self.base_url} ist nicht erreichbar ({error.reason}). "
                "Läuft die Instanz und stimmt der Port?")


def export_resource(client: ExportClient, resource: str, output_dir: str,
                    state: dict, page_size: int, since: str | None,
                    write_item) -> dict:
    """Exportiert eine Ressource vollständig seitenweise und aktualisiert den Fortsetzungszustand."""
    subdir = os.path.join(output_dir, resource)
    os.makedirs(subdir, exist_ok=True)

    after_id = int(state.get(resource, {}).get("afterId", 0))
    total = 0
    truncated = 0
    total_bytes = 0
    pages = 0

    while True:
        page = client.get_page(resource, after_id, page_size, since)
        items = page.get("items", [])
        pages += 1
        for item in items:
            write_item(subdir, item)
            total += 1
            if resource == "deliveries":
                total_bytes += int(item.get("sizeBytes", 0))
                if item.get("rawPayloadTruncated"):
                    truncated += 1
        continuation = page.get("continuation")
        if page.get("complete", True) or continuation is None:
            after_id = 0  # vollständig: der nächste Lauf beginnt wieder vorn bzw. am Ende
            # Die Marke wird bewusst auf die letzte rowid gesetzt, damit ein Folgelauf
            # nur neu eingegangene Belege nachlädt statt alles erneut zu lesen.
            if items:
                after_id = int(items[-1]["rowId"])
            break
        after_id = int(continuation["afterId"])

    state[resource] = {"afterId": after_id}
    return {"items": total, "pages": pages, "truncated": truncated, "bytes": total_bytes}


def write_delivery(subdir: str, item: dict) -> None:
    name = _sanitize_filename(item["deliveryId"])
    path = os.path.join(subdir, f"{name}.json")
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(item, handle, ensure_ascii=False, indent=2)
        handle.write("\n")


def write_workorder(subdir: str, item: dict) -> None:
    name = _sanitize_filename(item["orderId"])
    path = os.path.join(subdir, f"{name}.json")
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(item, handle, ensure_ascii=False, indent=2)
        handle.write("\n")


def main() -> int:
    parser = argparse.ArgumentParser(description="SCM-Nutzdaten-Export eines StatusServers (Schritt 0b).")
    parser.add_argument("--base-url", default=os.environ.get("SCM_EXPORT_BASE_URL"))
    parser.add_argument("--token", default=os.environ.get("SCM_EXPORT_TOKEN"))
    parser.add_argument("--output-dir", default=os.environ.get("SCM_EXPORT_DIR"))
    parser.add_argument("--page-size", type=int, default=200)
    parser.add_argument("--since", default=None,
                        help="Optionaler ISO-8601-UTC-Filter, z. B. 2026-01-01T00:00:00Z")
    args = parser.parse_args()

    if not args.base_url or not args.token or not args.output_dir:
        parser.error("--base-url, --token und --output-dir sind erforderlich "
                     "(oder SCM_EXPORT_BASE_URL/SCM_EXPORT_TOKEN/SCM_EXPORT_DIR setzen).")

    os.makedirs(args.output_dir, exist_ok=True)
    state_path = os.path.join(args.output_dir, "_state.json")
    state = {}
    if os.path.exists(state_path):
        with open(state_path, "r", encoding="utf-8") as handle:
            state = json.load(handle)

    client = ExportClient(args.base_url, args.token)
    page_size = max(1, min(200, args.page_size))

    print(f"Export von {client.base_url} nach {os.path.abspath(args.output_dir)} …")
    deliveries_stats = export_resource(
        client, "deliveries", args.output_dir, state, page_size, args.since, write_delivery)
    workorders_stats = export_resource(
        client, "work-orders", args.output_dir, state, page_size, args.since, write_workorder)

    with open(state_path, "w", encoding="utf-8") as handle:
        json.dump(state, handle, indent=2)
        handle.write("\n")

    print("Zusammenfassung")
    print(f"  Deliveries:  {deliveries_stats['items']} Belege in {deliveries_stats['pages']} Seiten, "
          f"{deliveries_stats['bytes']} Bytes Nutzdaten, "
          f"{deliveries_stats['truncated']} trunkiert (Grenze {TRUNCATION_LIMIT_BYTES} Bytes)")
    print(f"  Work-Orders: {workorders_stats['items']} Aufträge in {workorders_stats['pages']} Seiten")
    if deliveries_stats["truncated"]:
        print("  HINWEIS: Trunkierte Belege sind im Export markiert und werden vom "
              "Replay-Werkzeug übersprungen (dokumentierte Simulationsgrenze).")
    print("Export abgeschlossen.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
