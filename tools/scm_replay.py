#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Replay-Werkzeug für exportierte SCM-Webhook-Belege (Schritt 0b).

Liest ein mit ``scm_export.py`` erzeugtes Export-Verzeichnis und postet jeden Beleg
in ``ReceivedUtc``-Reihenfolge als echten HTTP-Webhook an den Webhook-Endpunkt einer
Ziel-StatusServer-Instanz:

    POST <ziel>/api/github-apps/<connectionId>/webhook
    Header: X-GitHub-Event, X-GitHub-Delivery, Content-Type: application/json,
            X-Hub-Signature-256: sha256=<frisch berechneter HMAC>

Die Signatur wird mit dem lokal konfigurierten Webhook-Secret der Zielinstanz neu
berechnet — das ist legitim, weil die Zustellung selbst simuliert wird; die
produktive Herkunft eines Belegs bleibt über ``PayloadSha256`` nachweisbar.

Trunkierte Belege (``rawPayloadTruncated == true``) werden übersprungen, gezählt und
berichtet: Eine abgeschnittene Payload ist kein vollständiger GitHub-Beleg mehr und
darf nicht als verfälschte Zustellung eingespielt werden (dokumentierte
Simulationsgrenze, siehe tools/README-nutzdaten.md).

Parameter per Argument oder Umgebungsvariable:

    --input-dir      / SCM_REPLAY_DIR           Export-Verzeichnis
    --target-base-url / SCM_REPLAY_BASE_URL     z. B. http://127.0.0.1:5081
    --connection-id  / SCM_REPLAY_CONNECTION    serverseitige Anbindungs-Id des Ziels (GUID)
    --secret         / SCM_REPLAY_SECRET        Webhook-Secret der Ziel-Anbindung
    --throttle-ms    / SCM_REPLAY_THROTTLE_MS   Wartezeit zwischen den Zustellungen (Standard 0)
"""

import argparse
import base64
import hashlib
import hmac
import json
import os
import sys
import time
import urllib.error
import urllib.request


# Die Windows-Konsole der Ausführungsumgebung ist häufig cp1252 — Nicht-ASCII-Ausgaben
# der Werkzeuge dürfen daran nicht scheitern.
try:
    sys.stdout.reconfigure(errors="replace")
    sys.stderr.reconfigure(errors="replace")
except Exception:
    pass


def load_deliveries(input_dir: str) -> list[dict]:
    subdir = os.path.join(input_dir, "deliveries")
    if not os.path.isdir(subdir):
        raise SystemExit(f"FEHLER: Kein deliveries-Verzeichnis in {input_dir} — zuerst scm_export.py ausführen.")
    items = []
    for name in sorted(os.listdir(subdir)):
        if not name.endswith(".json"):
            continue
        with open(os.path.join(subdir, name), "r", encoding="utf-8") as handle:
            items.append(json.load(handle))
    # Verbindliche Zustellreihenfolge: der Empfangszeitpunkt der Quellinstanz,
    # bei Gleichstand die rowid als stabiler Tiebreaker.
    items.sort(key=lambda item: (item.get("receivedUtc", ""), int(item.get("rowId", 0))))
    return items


def post_webhook(target_base_url: str, connection_id: str, secret: str,
                 delivery_id: str, event_type: str, raw_payload: bytes) -> tuple[int, str]:
    signature = "sha256=" + hmac.new(
        secret.encode("utf-8"), raw_payload, hashlib.sha256).hexdigest()
    url = f"{target_base_url.rstrip('/')}/api/github-apps/{connection_id}/webhook"
    request = urllib.request.Request(url, data=raw_payload, method="POST", headers={
        "Content-Type": "application/json",
        "X-GitHub-Event": event_type,
        "X-GitHub-Delivery": delivery_id,
        "X-Hub-Signature-256": signature,
        "User-Agent": "softwareschmiede-scm-replay/1.0",
    })
    try:
        with urllib.request.urlopen(request, timeout=60) as response:
            return response.status, response.read().decode("utf-8", errors="replace")[:200]
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode("utf-8", errors="replace")[:200]
    except urllib.error.URLError as error:
        raise SystemExit(
            f"FEHLER: Die Zielinstanz unter {target_base_url} ist nicht erreichbar ({error.reason}).")


def main() -> int:
    parser = argparse.ArgumentParser(description="Replay exportierter SCM-Webhook-Belege an eine lokale StatusServer-Instanz.")
    parser.add_argument("--input-dir", default=os.environ.get("SCM_REPLAY_DIR"))
    parser.add_argument("--target-base-url", default=os.environ.get("SCM_REPLAY_BASE_URL"))
    parser.add_argument("--connection-id", default=os.environ.get("SCM_REPLAY_CONNECTION"))
    parser.add_argument("--secret", default=os.environ.get("SCM_REPLAY_SECRET"))
    parser.add_argument("--throttle-ms", type=int, default=int(os.environ.get("SCM_REPLAY_THROTTLE_MS", "0")))
    args = parser.parse_args()

    missing = [name for name, value in [
        ("--input-dir", args.input_dir), ("--target-base-url", args.target_base_url),
        ("--connection-id", args.connection_id), ("--secret", args.secret)] if not value]
    if missing:
        parser.error("Erforderliche Parameter fehlen: " + ", ".join(missing))

    deliveries = load_deliveries(args.input_dir)
    print(f"Replay von {len(deliveries)} exportierten Belegen an {args.target_base_url} "
          f"(Anbindung {args.connection_id}) …")

    accepted = 0
    duplicates = 0
    skipped_truncated: list[str] = []
    errors: list[tuple[str, int, str]] = []

    for item in deliveries:
        delivery_id = item["deliveryId"]
        if item.get("rawPayloadTruncated"):
            skipped_truncated.append(delivery_id)
            continue
        raw_payload = base64.b64decode(item["rawPayload"])
        status, body = post_webhook(
            args.target_base_url, args.connection_id, args.secret,
            delivery_id, item["eventType"], raw_payload)
        if status == 202:
            if "duplicate" in body:
                duplicates += 1
            else:
                accepted += 1
        else:
            errors.append((delivery_id, status, body.strip()))
            print(f"  FEHLER bei {delivery_id}: HTTP {status} — {body.strip()}")
        if args.throttle_ms > 0:
            time.sleep(args.throttle_ms / 1000.0)

    print("Zusammenfassung")
    print(f"  Angenommen (neu):   {accepted}")
    print(f"  Duplikate quittiert: {duplicates}")
    print(f"  Übersprungen (trunkiert): {len(skipped_truncated)}")
    for delivery_id in skipped_truncated:
        print(f"    - {delivery_id}")
    print(f"  Fehler:             {len(errors)}")
    if errors:
        print("  Fehlerdetails:")
        for delivery_id, status, body in errors:
            print(f"    - {delivery_id}: HTTP {status} — {body}")
    print("Replay abgeschlossen." if not errors else "Replay mit Fehlern abgeschlossen.")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
