#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Seed-Helfer für eine lokale StatusServer-Simulationsinstanz (Schritt 0b).

Die Webhook-Annahme des StatusServers ist bewusst strikt an eine registrierte
GitHub-App-Anbindung gebunden: Der Endpunkt ``/api/github-apps/{connectionId}/webhook``
kennt die Anbindung nur aus der Server-Datenbank, und das zugehörige Webhook-Secret
liegt ausschließlich im AES-256-GCM-geschützten SecretStorage. Dieser Helfer richtet
eine frische lokale Instanz vollständig ein:

1. Relay-Token direkt in der SQLite-Datenbank eintragen
   (Klartext niemals gespeichert — nur der Base64-SHA-256-Hash, exakt wie der Server).
   Hintergrund: Die Admin-API der GitHub-App-Anbindungen ist über Relay-Tokens
   abgesichert, eine frische Datenbank enthält aber noch keines — der direkte
   Datenbankeintrag ist der dokumentierte Bootstrap-Ausweg der lokalen Simulation.
2. Anbindung über die echte Admin-API ``POST /api/admin/github-apps/`` anlegen —
   damit schreibt der Server das Webhook-Secret selbst korrekt verschlüsselt in
   seinen SecretStorage (dieser Weg ist absichtlich nicht per SQL nachgebaut).
3. Optional den Installations-Fixture-Webhook einschleusen, damit die
   Installation↔Repository-Zuordnung entsteht, ohne die der Transformer jede
   fachliche Nutzlast als nicht zugeordnet ablehnen würde.

Der eingebettete RSA-Private-Key ist ein reines Wegwerf-Testschlüsselpaar der lokalen
Simulation: Er wird nirgends bei GitHub registriert, verlässt den eigenen Rechner nicht
und existiert nur, weil die Anbindungs-Validierung einen strukturell gültigen
PEM-Private-Key verlangt. Produktiv wird niemals dieser Schlüssel verwendet.

Aufruf:
    python local_instance_seed.py --base-url http://127.0.0.1:5080 \
        --database <pfad/zur/statusserver.db> --output <pfad/zur/seed.json>
"""

import argparse
import base64
import hashlib
import hmac
import json
import os
import secrets
import sqlite3
import sys
import time
import urllib.error
import urllib.request

# Reines Wegwerf-Testschlüsselpaar der lokalen Simulation (siehe Modulkommentar).
TEST_PRIVATE_KEY_PEM = """-----BEGIN PRIVATE KEY-----
MIIEvAIBADANBgkqhkiG9w0BAQEFAASCBKYwggSiAgEAAoIBAQDFJRNfwocbO1vG
8cZ9bWgLmf6/a1gTBgyIdhlUzHr0OiE1e93U1DyC6V1csNN0u5O+CNPlRlOk0Dz7
Xd2SP5VUBvh2SPlDNqdP8NVujXR09AwUgEoZQxvmtUbxPlMa9gFSEvHspbYRIEYr
ro4eTbSbQ9ch5uo4YNjaWM5N0ZPFSlnVA6fFtmOGjjt77/6a92zpVzaPaKNXxAd2
8T9XzF0uwRi7vkzLwRkIu+KYH5hlHohq9XTyFhQW1i3blSGspQsn3yXV6EJj55ew
1nOCXYJOJRdbjXntUFMhSiENqzMtVmPyFNMm0CJXwUKO1gzyVjO/id3JjLATw6gr
xGPGrZfjAgMBAAECggEAIXhacjMOCg8JVVzd5JSLChEygWAhm1U3EoHuagmvRECM
O87UShpgTZ9+FMsGk3Z3LlfEVdQbRkt+VvTINdiqqxHl4/seqo0gWb+bFMJaR7LZ
TC+9pM1ScthK+5EnvdePQNZrkVBO+Vhf4XGoujdaFtQtNZnFIR48ItHZ8LdIncFl
3QGJfaJp7FMB/CKilJkB2kcbAybEChY42Pq0djb1jWueDARDEeICka4eBKRggPar
QuDRDgpFMzs/6Zb01UHw3HfnqojJtnIUbK42/ZwU4T9aBXUYJIXyUkFrAVWwviHv
1oCEozHiFN4NnDbkf3rKpuy/7N0E3Z5/BJMg0KI2VQKBgQDsvD8pc5EEVZdhvgQL
mFjU9uxEiBoBXhiMJ6MbmvNPRt4W5b+DBv1D5Etpyocf3S099M2hp5l/mq5BQZnE
cyltL4bZnx3EE1AZ+e3ZbgyTQGMLnzIX0aRTlgoZgTuacY31L+xlg27MoTK4hQYl
YAnznohM6AjAWDN1poWicM61PwKBgQDVMBDJ2kabE3JINk8ZDH/eCN/pf4Ssp4lL
CLoAyklT7w+2dUvl3qW0XOWi4QdDXObf4BJcPRmU/bo3139FhXAcOrSsGhD/BFYJ
Mf+4mos/h1PgcFjQxkZusQwGbUdF6IeVvFEyCtAT/wGdaqFaryHDUPr3T37bntFa
bSzecjpAXQKBgHjtTAJbkzc4lYSLMLvPjYjzvQrgzw/lxfpKAQqH40OaurXNlD9V
Iag9hLw8hTukmoisdSHfYAyLsfmJjgeIoB+zCFo/6k+PYfpy7amEio3pdO6p2kfK
gftkiDIxDoY8/TvCyCmusrl6mlMhOFt9LHgyggNu/5FpPJgbgOXSY/S3AoGAOgXL
+/RBlUF0sDy/yHSDdL37m0SOqqMqldZ5MW/dB1AgeatxDc5MUUubYHpYjLgDSlll
Bd/HT6rC/SHUzOolejlsJQ8vIwleFUCbdfXyAkdlx8csFR5x2vyq5jDl3hwMku9f
NfyFZ3vXR63W3qSdztgChj8HquSN3Eusk5qJSi0CgYBsoUt01iYMcsyQbdszprri
LA23UD9Wf/axAXxoejwWd9bB9Ydh/bM3aySZyKer8pu7otDzn10TAP/jh/c24EtV
EEu4rEbgKQn9yRmWHA2ob6J9Uh8sN4Vg+Iu/K//j+tz2HOlffe7qHtuQ8QzBeqJv
W/ac+uHl868u53yCoUnAtg==
-----END PRIVATE KEY-----"""


# Die Windows-Konsole der Ausführungsumgebung ist häufig cp1252 — Nicht-ASCII-Ausgaben
# der Werkzeuge dürfen daran nicht scheitern.
try:
    sys.stdout.reconfigure(errors="replace")
    sys.stderr.reconfigure(errors="replace")
except Exception:
    pass


def relay_token_hash(plaintext: str) -> str:
    """Bildet den serverseitigen Token-Hash exakt nach: Base64(SHA-256(UTF-8-Klartext))."""
    return base64.b64encode(hashlib.sha256(plaintext.encode("utf-8")).digest()).decode("ascii")


def insert_relay_token(database_path: str, plaintext: str, timeout_seconds: float = 30.0) -> None:
    """Trägt ein Relay-Token direkt in der SQLite-Datenbank ein (Bootstrap, siehe Modulkommentar).

    Wartet dabei großzügig auf das Schema: Die erste Server-Ausführung legt die
    Migrationen erst an, während der Helfer bereits läuft."""
    deadline = time.time() + timeout_seconds
    token_hash = relay_token_hash(plaintext)
    now_ms = int(time.time() * 1000)
    while True:
        try:
            connection = sqlite3.connect(database_path, timeout=10.0)
            try:
                connection.execute(
                    'INSERT INTO "RelayTokens" ("Label", "TokenHash", "ConsumerKind", "CreatedUtc", "RevokedUtc") '
                    "VALUES (?, ?, ?, ?, NULL)",
                    ("lokale-simulation", token_hash, "Classic", now_ms))
                connection.commit()
                return
            finally:
                connection.close()
        except sqlite3.OperationalError as error:
            if time.time() > deadline:
                raise SystemExit(
                    f"FEHLER: Die RelayTokens-Tabelle in {database_path} blieb unerreichbar: {error}")
            time.sleep(0.5)
        except sqlite3.IntegrityError:
            # Bereits vorhanden (wiederholter Lauf) — das Token ist ohnehin idempotent gedacht,
            # aber der Klartext ist dann unbekannt: klar abbrechen statt stillschweigend weiterzumachen.
            raise SystemExit(
                "FEHLER: In der Datenbank existiert bereits ein Token 'lokale-simulation' — "
                "für eine frische Simulation bitte eine neue Datenbank verwenden.")


def post_json(url: str, bearer_token: str | None, body: dict | None,
              raw: bytes | None = None, extra_headers: dict | None = None) -> tuple[int, str]:
    data = raw if raw is not None else json.dumps(body).encode("utf-8")
    headers = {"Content-Type": "application/json"}
    if bearer_token:
        headers["Authorization"] = f"Bearer {bearer_token}"
    if extra_headers:
        headers.update(extra_headers)
    request = urllib.request.Request(url, data=data, method="POST", headers=headers)
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            return response.status, response.read().decode("utf-8", errors="replace")
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode("utf-8", errors="replace")


def create_connection(base_url: str, relay_plaintext: str, webhook_secret: str, name: str) -> str:
    status, body = post_json(f"{base_url.rstrip('/')}/api/admin/github-apps/", relay_plaintext, {
        "name": name,
        "appId": 123456,
        "privateKey": TEST_PRIVATE_KEY_PEM,
        "webhookSecret": webhook_secret,
    })
    if status not in (200, 201):
        raise SystemExit(f"FEHLER: Die Anbindung konnte nicht angelegt werden — HTTP {status}: {body[:300]}")
    return json.loads(body)["id"]


def sign(secret: str, payload: bytes) -> str:
    return "sha256=" + hmac.new(secret.encode("utf-8"), payload, hashlib.sha256).hexdigest()


def post_webhook(base_url: str, connection_id: str, secret: str,
                 delivery_id: str, event_type: str, payload: bytes) -> tuple[int, str]:
    return post_json(
        f"{base_url.rstrip('/')}/api/github-apps/{connection_id}/webhook",
        None, None, raw=payload, extra_headers={
            "X-GitHub-Event": event_type,
            "X-GitHub-Delivery": delivery_id,
            "X-Hub-Signature-256": sign(secret, payload),
        })


def main() -> int:
    parser = argparse.ArgumentParser(description="Seed einer lokalen StatusServer-Simulationsinstanz.")
    parser.add_argument("--base-url", required=True)
    parser.add_argument("--database", required=True, help="Pfad zur statusserver.db der Instanz")
    parser.add_argument("--output", required=True, help="Zielpfad der seed.json (Zugangsdaten der Instanz)")
    parser.add_argument("--name", default="lokale-simulation")
    parser.add_argument("--with-installation-fixture", default=None,
                        help="Optionaler Pfad eines installation-Fixtures, das direkt eingespielt wird")
    parser.add_argument("--installation-delivery-id", default="00000000-0000-4000-8000-000000000001")
    args = parser.parse_args()

    relay_plaintext = base64.urlsafe_b64encode(secrets.token_bytes(32)).decode("ascii").rstrip("=")
    webhook_secret = "lokal-" + secrets.token_hex(20)

    print(f"Trage Bootstrap-Relay-Token in {args.database} ein …")
    insert_relay_token(args.database, relay_plaintext)

    print("Lege GitHub-App-Anbindung über die Admin-API an …")
    connection_id = create_connection(args.base_url, relay_plaintext, webhook_secret, args.name)
    print(f"  Anbindungs-Id: {connection_id}")

    installation_posted = False
    if args.with_installation_fixture:
        with open(args.with_installation_fixture, "rb") as handle:
            payload = handle.read()
        status, body = post_webhook(
            args.base_url, connection_id, webhook_secret,
            args.installation_delivery_id, "installation", payload)
        if status != 202:
            raise SystemExit(f"FEHLER: Das Installations-Fixture wurde abgelehnt — HTTP {status}: {body[:300]}")
        installation_posted = True
        print("  Installations-Fixture eingespielt (HTTP 202).")

    seed = {
        "baseUrl": args.base_url,
        "database": os.path.abspath(args.database),
        "connectionId": connection_id,
        "webhookSecret": webhook_secret,
        "relayTokenPlaintext": relay_plaintext,
        "installationFixturePosted": installation_posted,
    }
    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    with open(args.output, "w", encoding="utf-8") as handle:
        json.dump(seed, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    print(f"Seed-Zugangsdaten geschrieben: {args.output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
