#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Ende-zu-Ende-Selbsttest der Export-/Replay-Werkzeuge (Schritt 0b, zentraler Nachweis).

Ablauf:
1. Zwei frische lokale StatusServer-Instanzen A und B starten (eigene Ports, eigene
   SQLite-Datenbanken, eigene SecretStorages — unter localinstance-data/selftest-a|b).
2. Beide Instanzen seeden (Bootstrap-Relay-Token + GitHub-App-Anbindung über die echte
   Admin-API).
3. Die fünf Fixture-Payloads aus tools/fixtures/ als signierte Webhooks an A einschleusen
   (Installation, Issue-Eröffnung, -Zuweisung, Kommentar, -Schließung).
4. Export aus A mit tools/scm_export.py.
5. Replay des Exports nach B mit tools/scm_replay.py (frische Signatur mit Bs Secret).
6. Verifikation per direktem SQLite-Vergleich: B muss dieselben Deliveries
   (DeliveryId + PayloadSha256) und dieselben SCM-Ereignisidentitäten (EventKey aus
   dem EventJson der ScmWorkOrders) enthalten wie A.
7. Beide Testinstanzen wieder beenden — ausschließlich die von diesem Skript
   gestarteten Prozesse.

Aufruf aus dem Repo-Wurzelverzeichnis:
    python tools/local-instance/selftest_replay.py
"""

import json
import os
import shutil
import sqlite3
import subprocess
import sys
import time
import urllib.error
import urllib.request

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
SERVER_DLL = os.path.join(
    REPO_ROOT, "server", "Softwareschmiede.StatusServer", "bin", "Debug", "net11.0",
    "Softwareschmiede.StatusServer.dll")
TOOLS_DIR = os.path.join(REPO_ROOT, "tools")
FIXTURES_DIR = os.path.join(TOOLS_DIR, "fixtures")
DATA_ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "localinstance-data")

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import local_instance_seed as seed  # noqa: E402


# Die Windows-Konsole der Ausführungsumgebung ist häufig cp1252 — Nicht-ASCII-Ausgaben
# der Werkzeuge dürfen daran nicht scheitern.
try:
    sys.stdout.reconfigure(errors="replace")
    sys.stderr.reconfigure(errors="replace")
except Exception:
    pass


def start_instance(name: str, port: int) -> dict:
    """Startet eine frische Instanz als Kindprozess und wartet auf ihre Bereitschaft."""
    data_dir = os.path.join(DATA_ROOT, name)
    if os.path.isdir(data_dir):
        shutil.rmtree(data_dir)
    os.makedirs(data_dir)
    secrets_dir = os.path.join(data_dir, "secrets")
    os.makedirs(secrets_dir)

    import secrets as secrets_module
    import base64
    admin_token = base64.b64encode(secrets_module.token_bytes(32)).decode("ascii")
    master_key = base64.b64encode(secrets_module.token_bytes(32)).decode("ascii")
    database_path = os.path.join(data_dir, "statusserver.db")

    env = dict(os.environ)
    env["ASPNETCORE_URLS"] = f"http://127.0.0.1:{port}"
    env["Data__DatabasePath"] = database_path
    env["Data__SecretsDirectory"] = secrets_dir
    env["SecretStorage__MasterKey"] = master_key
    env["McpAdmin__Token"] = admin_token
    env["Update__Enabled"] = "false"
    env["Update__HostedServicesEnabled"] = "false"

    out_log = open(os.path.join(data_dir, "server.out.log"), "w", encoding="utf-8")
    process = subprocess.Popen(
        ["dotnet", SERVER_DLL], cwd=data_dir, env=env,
        stdout=out_log, stderr=subprocess.STDOUT)

    instance = {
        "name": name, "port": port, "dataDir": data_dir, "databasePath": database_path,
        "adminToken": admin_token, "masterKey": master_key,
        "baseUrl": f"http://127.0.0.1:{port}", "process": process, "outLog": out_log,
    }

    # Bereitschaft: der Export-Endpunkt antwortet erst, wenn die Migrationen durch
    # und die HTTP-Pipeline aktiv ist — exakt die für den Selbsttest relevante Sicht.
    deadline = time.time() + 90
    url = f"{instance['baseUrl']}/api/admin/scm-export/deliveries?pageSize=1"
    while True:
        if process.poll() is not None:
            raise SystemExit(f"FEHLER: Instanz {name} ist beim Start abgestürzt — siehe {data_dir}/server.out.log")
        try:
            request = urllib.request.Request(url, headers={"Authorization": f"Bearer {admin_token}"})
            with urllib.request.urlopen(request, timeout=5) as response:
                if response.status == 200:
                    break
        except Exception:
            pass
        if time.time() > deadline:
            raise SystemExit(f"FEHLER: Instanz {name} wurde nicht rechtzeitig bereit — siehe {data_dir}/server.out.log")
        time.sleep(0.5)
    print(f"  Instanz {name} bereit auf {instance['baseUrl']} (PID {process.pid}).")
    return instance


def seed_instance(instance: dict) -> dict:
    args = type("Args", (), {
        "base_url": instance["baseUrl"],
        "database": instance["databasePath"],
        "output": os.path.join(instance["dataDir"], "seed.json"),
        "name": f"selbsttest-{instance['name']}",
        "with_installation_fixture": None,
        "installation_delivery_id": "00000000-0000-4000-8000-000000000001",
    })()
    relay_plaintext = seed.base64.urlsafe_b64encode(seed.secrets.token_bytes(32)).decode("ascii").rstrip("=")
    webhook_secret = "lokal-" + seed.secrets.token_hex(20)
    seed.insert_relay_token(instance["databasePath"], relay_plaintext)
    connection_id = seed.create_connection(instance["baseUrl"], relay_plaintext, webhook_secret, args.name)
    result = {
        "connectionId": connection_id,
        "webhookSecret": webhook_secret,
        "relayTokenPlaintext": relay_plaintext,
    }
    with open(args.output, "w", encoding="utf-8") as handle:
        json.dump({**result, "baseUrl": instance["baseUrl"]}, handle, indent=2)
    print(f"  Instanz {instance['name']} geseedet — Anbindung {connection_id}.")
    return result


def post_fixtures(instance: dict, connection_id: str, secret: str) -> int:
    with open(os.path.join(FIXTURES_DIR, "fixtures.json"), "r", encoding="utf-8") as handle:
        manifest = json.load(handle)
    posted = 0
    for entry in manifest:
        with open(os.path.join(FIXTURES_DIR, entry["file"]), "rb") as handle:
            payload = handle.read()
        status, body = seed.post_webhook(
            instance["baseUrl"], connection_id, secret,
            entry["deliveryId"], entry["eventType"], payload)
        if status != 202:
            raise SystemExit(
                f"FEHLER: Fixture {entry['file']} wurde von Instanz {instance['name']} abgelehnt — "
                f"HTTP {status}: {body[:300]}")
        posted += 1
        print(f"  {entry['file']} → HTTP 202 ({entry['eventType']})")
    return posted


def run_tool(script: str, arguments: list[str]) -> int:
    env = dict(os.environ)
    env["PYTHONIOENCODING"] = "utf-8"
    result = subprocess.run(
        [sys.executable, os.path.join(TOOLS_DIR, script)] + arguments,
        capture_output=True, text=True, encoding="utf-8", errors="replace", env=env)
    sys.stdout.write(result.stdout)
    if result.returncode != 0:
        sys.stderr.write(result.stderr)
        raise SystemExit(f"FEHLER: {script} endete mit Code {result.returncode}.")
    return result.returncode


def read_deliveries(database_path: str) -> set[tuple[str, str]]:
    connection = sqlite3.connect(database_path, timeout=10.0)
    try:
        rows = connection.execute(
            'SELECT "DeliveryId", "PayloadSha256" FROM "GitHubWebhookDeliveries"').fetchall()
        return {(row[0], row[1]) for row in rows}
    finally:
        connection.close()


def collect_event_keys(value, found: list[str]) -> None:
    """Sammelt rekursiv alle EventKey-Werte eines EventJson-Dokuments —
    die Ereignisidentität des generischen SCM-Modells."""
    if isinstance(value, dict):
        for key, item in value.items():
            if key.lower() == "eventkey" and isinstance(item, str):
                found.append(item)
            else:
                collect_event_keys(item, found)
    elif isinstance(value, list):
        for item in value:
            collect_event_keys(item, found)


def read_work_order_identities(database_path: str) -> list[str]:
    connection = sqlite3.connect(database_path, timeout=10.0)
    try:
        rows = connection.execute('SELECT "EventJson" FROM "ScmWorkOrders"').fetchall()
        keys: list[str] = []
        for (event_json,) in rows:
            collect_event_keys(json.loads(event_json), keys)
        return sorted(keys)
    finally:
        connection.close()


def count_work_orders(database_path: str) -> int:
    connection = sqlite3.connect(database_path, timeout=10.0)
    try:
        return connection.execute('SELECT COUNT(*) FROM "ScmWorkOrders"').fetchone()[0]
    finally:
        connection.close()


def main() -> int:
    if not os.path.exists(SERVER_DLL):
        raise SystemExit(f"FEHLER: Server-Build fehlt ({SERVER_DLL}) — bitte zuerst dotnet build ausführen.")

    print("=== Schritt 0b — Ende-zu-Ende-Selbsttest Export/Replay ===")
    os.makedirs(DATA_ROOT, exist_ok=True)
    instances = []
    try:
        print("\n[1] Starte Instanzen A (5091) und B (5092) …")
        instance_a = start_instance("selftest-a", 5091)
        instances.append(instance_a)
        instance_b = start_instance("selftest-b", 5092)
        instances.append(instance_b)

        print("\n[2] Seede beide Instanzen (Anbindung + Webhook-Secret) …")
        seed_a = seed_instance(instance_a)
        seed_b = seed_instance(instance_b)

        print("\n[3] Spiele 5 Fixture-Belege in A ein …")
        posted = post_fixtures(instance_a, seed_a["connectionId"], seed_a["webhookSecret"])

        export_dir = os.path.join(DATA_ROOT, "selftest-export")
        if os.path.isdir(export_dir):
            shutil.rmtree(export_dir)
        print("\n[4] Export aus A …")
        run_tool("scm_export.py", [
            "--base-url", instance_a["baseUrl"],
            "--token", instance_a["adminToken"],
            "--output-dir", export_dir])

        print("\n[5] Replay des Exports nach B …")
        run_tool("scm_replay.py", [
            "--input-dir", export_dir,
            "--target-base-url", instance_b["baseUrl"],
            "--connection-id", seed_b["connectionId"],
            "--secret", seed_b["webhookSecret"]])

        # Der Fanout in die Arbeitsaufträge erfolgt synchron innerhalb der Webhook-Annahme;
        # eine kurze Schonfrist deckt lediglich die finale SQLite-Durablesse ab.
        time.sleep(1.0)

        print("\n[6] Verifikation per SQLite-Vergleich …")
        deliveries_a = read_deliveries(instance_a["databasePath"])
        deliveries_b = read_deliveries(instance_b["databasePath"])
        keys_a = read_work_order_identities(instance_a["databasePath"])
        keys_b = read_work_order_identities(instance_b["databasePath"])
        orders_a = count_work_orders(instance_a["databasePath"])
        orders_b = count_work_orders(instance_b["databasePath"])

        missing_in_b = deliveries_a - deliveries_b
        extra_in_b = deliveries_b - deliveries_a

        print(f"  Deliveries in A: {len(deliveries_a)}, in B: {len(deliveries_b)}")
        print(f"  ScmWorkOrders in A: {orders_a}, in B: {orders_b}")
        print(f"  Ereignisidentitäten (EventKeys) in A: {len(keys_a)}, in B: {len(keys_b)}")

        success = True
        if missing_in_b or extra_in_b:
            success = False
            print("  VERGLEICH DELIVERIES: ABWEICHUNG")
            for entry in sorted(missing_in_b):
                print(f"    fehlt in B: {entry[0]}")
            for entry in sorted(extra_in_b):
                print(f"    zusätzlich in B: {entry[0]}")
        else:
            print("  VERGLEICH DELIVERIES: identisch (DeliveryId + PayloadSha256)")

        if keys_a != keys_b:
            success = False
            print("  VERGLEICH EREIGNISIDENTITÄTEN: ABWEICHUNG")
            print(f"    nur in A: {sorted(set(keys_a) - set(keys_b))}")
            print(f"    nur in B: {sorted(set(keys_b) - set(keys_a))}")
        else:
            print("  VERGLEICH EREIGNISIDENTITÄTEN: identisch (EventKeys aus EventJson)")

        print("\n=== SELBSTTEST " + ("ERFOLGREICH" if success else "FEHLGESCHLAGEN") + " ===")
        print(f"Ergebnis: {posted} Fixture-Belege in A eingespielt, {len(deliveries_a)} Deliveries exportiert "
              f"und nach B replayt; {orders_b} ScmWorkOrders in B; Vergleich "
              + ("ohne jede Abweichung." if success else "mit Abweichungen (siehe oben)."))
        return 0 if success else 1
    finally:
        # Ausschließlich die von diesem Skript gestarteten Kindprozesse beenden.
        for instance in instances:
            process = instance.get("process")
            if process and process.poll() is None:
                print(f"  Beende Testinstanz {instance['name']} (PID {process.pid}) …")
                process.terminate()
                try:
                    process.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    process.kill()
            if instance.get("outLog"):
                instance["outLog"].close()


if __name__ == "__main__":
    sys.exit(main())
