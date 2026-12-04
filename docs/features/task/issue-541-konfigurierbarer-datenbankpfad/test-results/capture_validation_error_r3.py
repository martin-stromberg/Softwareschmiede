# Capture-Session Runde 3: Validierungsfehlermeldung in den Einstellungen.
# Startet die App aus dem Build-Verzeichnis mit Test-Bootstrap-Konfiguration (Modus Custom),
# navigiert per UI-Automation in die Einstellungen, setzt einen ungueltigen Pfad (%TYP0%,
# nicht aufloesbare Umgebungsvariable), klickt Speichern und capturet die sichtbare
# Validierungsfehlermeldung. Beendet nur die selbst gestartete PID.
import ctypes
import json
import os
import subprocess
import sys
import time
import uuid
from ctypes import wintypes

import uiautomation as auto
from PIL import ImageGrab

OUT = os.path.dirname(os.path.abspath(__file__))
RAW = os.path.join(OUT, "raw-captures-validation-r3")
os.makedirs(RAW, exist_ok=True)

APP_EXE = r"D:\Repositories\softwareschmiede\cb07db64-f351-4ade-b264-9e71d18e7e2e\src\Softwareschmiede.App\bin\Debug\net11.0-windows10.0.17763.0\Softwareschmiede.App.exe"

user32 = ctypes.windll.user32
try:
    user32.SetProcessDPIAware()
except Exception:
    pass
user32.EnumWindows.argtypes = [ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM), wintypes.LPARAM]
user32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
user32.GetWindowTextLengthW.argtypes = [wintypes.HWND]
user32.IsWindowVisible.argtypes = [wintypes.HWND]
user32.GetWindowRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]


def enum_windows():
    result = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def callback(hwnd, lparam):
        if not user32.IsWindowVisible(hwnd):
            return True
        length = user32.GetWindowTextLengthW(hwnd)
        if length == 0:
            return True
        buf = ctypes.create_unicode_buffer(length + 1)
        user32.GetWindowTextW(hwnd, buf, length + 1)
        rect = wintypes.RECT()
        user32.GetWindowRect(hwnd, ctypes.byref(rect))
        pid = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        box = (rect.left, rect.top, rect.right, rect.bottom)
        if box[2] > box[0] and box[3] > box[1]:
            result.append((hwnd, buf.value, box, pid.value))
        return True

    user32.EnumWindows(callback, 0)
    return result


def capture(box, path):
    ImageGrab.grab(bbox=box, all_screens=True).save(path)
    print("captured", path, flush=True)


def foreground(hwnd):
    user32.ShowWindow(hwnd, 9)  # SW_RESTORE
    user32.SetForegroundWindow(hwnd)
    time.sleep(0.4)


def main():
    test_root = os.path.join(os.environ["TEMP"], "sws-dbpath-validcap-" + uuid.uuid4().hex[:8])
    os.makedirs(test_root, exist_ok=True)
    custom_path = os.path.join(test_root, "softwareschmiede.db")

    bootstrap = os.path.join(test_root, "bootstrap.json")
    with open(bootstrap, "w", encoding="utf-8") as fh:
        json.dump({"mode": 1, "customPath": custom_path, "pendingCopy": None}, fh)

    # Temporaer benutzerspezifisches WPF-Software-Rendering aktivieren, damit die
    # Bildschirm-Captures in dieser Sandbox den gerenderten Inhalt zeigen (Hardware-
    # Rendering liefert hier leere/weisse Fensterinhalte). Wird im finally entfernt.
    import winreg
    avalon_key_path = r"Software\Microsoft\Avalon.Graphics"
    swrender_created_key = False
    swrender_created_value = False
    try:
        try:
            key = winreg.OpenKey(winreg.HKEY_CURRENT_USER, avalon_key_path, 0, winreg.KEY_SET_VALUE | winreg.KEY_QUERY_VALUE)
        except FileNotFoundError:
            key = winreg.CreateKey(winreg.HKEY_CURRENT_USER, avalon_key_path)
            swrender_created_key = True
        try:
            winreg.QueryValueEx(key, "DisableHWAcceleration")
        except FileNotFoundError:
            swrender_created_value = True
        winreg.SetValueEx(key, "DisableHWAcceleration", 0, winreg.REG_DWORD, 1)
        key.Close()
        print("software rendering aktiviert (temporaer)", flush=True)
    except Exception as exc:
        print("WARNUNG: Software-Rendering konnte nicht aktiviert werden:", exc, flush=True)

    env = dict(os.environ)
    env["SOFTWARESCHMIEDE_TEST_MODE"] = "1"
    env["SOFTWARESCHMIEDE_TEST_BOOTSTRAP_CONFIG_PATH"] = bootstrap
    env.pop("SOFTWARESCHMIEDE_TEST_DB_PATH", None)

    proc = subprocess.Popen([APP_EXE], env=env)
    print("app pid:", proc.pid, flush=True)

    try:
        # Auf das Hauptfenster der selbst gestarteten PID warten — niemals fremde
        # Softwareschmiede-Fenster bedienen.
        main_hwnd = None
        deadline = time.time() + 40
        while time.time() < deadline:
            for hwnd, title, box, pid in enum_windows():
                if pid == proc.pid and title.startswith("Softwareschmiede"):
                    main_hwnd = (hwnd, title, box)
                    break
            if main_hwnd:
                break
            time.sleep(0.5)
        if not main_hwnd:
            print("FEHLER: Hauptfenster nicht gefunden", flush=True)
            return 1
        hwnd, title, box = main_hwnd
        print("main window:", title, box, flush=True)
        time.sleep(4)  # Initialisierung abwarten

        foreground(hwnd)
        root = auto.ControlFromHandle(hwnd)
        if not root:
            print("FEHLER: UIA-Wurzel nicht erreichbar", flush=True)
            return 1

        # Navigation zu den Einstellungen ueber den Nav-Eintrag (Button, ggf. mit
        # fuehrendem Leerzeichen im Namen — siehe SettingsButtonNames in WpfTestBase).
        nav = None
        for name in (" Einstellungen", "Einstellungen"):
            candidate = root.ButtonControl(Name=name, searchDepth=20)
            if candidate.Exists(3):
                nav = candidate
                break
        if nav is None:
            # Fallback: generischer Control-Typ.
            for name in (" Einstellungen", "Einstellungen"):
                candidate = root.Control(Name=name, searchDepth=20)
                if candidate.Exists(2):
                    nav = candidate
                    break
        if nav is None:
            print("FEHLER: Nav-Eintrag Einstellungen nicht gefunden", flush=True)
            return 1
        nav.Click(simulateMove=False)
        time.sleep(3)

        # Tab "Allgemein" ist der Standard-Start-Tab der Einstellungen.
        # ComboBox-Modus ist durch die Bootstrap-Konfiguration bereits "Eigener Speicherort".
        path_box = root.EditControl(Name="DatabaseCustomPath", searchDepth=30)
        if not path_box.Exists(8):
            print("FEHLER: DatabaseCustomPath nicht gefunden", flush=True)
            capture(box, os.path.join(RAW, "debug-no-pathbox.png"))
            return 1
        path_box.SetFocus()
        time.sleep(0.3)
        try:
            path_box.GetValuePattern().SetValue("C:\\daten\\%TYP0%\\softwareschmiede.db")
        except Exception as exc:
            print("ValuePattern fehlgeschlagen, Fallback SendKeys:", exc, flush=True)
            path_box.Click(simulateMove=False)
            auto.SendKeys("{Ctrl}a", interval=0.02)
            auto.SendKeys("C:\\daten\\%TYP0%\\softwareschmiede.db", interval=0.01)
        time.sleep(0.5)

        foreground(hwnd)
        capture(box, os.path.join(RAW, "settings-invalid-entered.png"))

        # Speichern klicken (AutomationName "Save") — die Validierung muss die
        # Fehlermeldung einblenden. Invoke-Pattern, damit keine Bildschirmposition nötig ist.
        save_btn = root.ButtonControl(Name="Save", searchDepth=30)
        if not save_btn.Exists(5):
            print("FEHLER: Save-Button nicht gefunden", flush=True)
            return 1
        try:
            save_btn.GetInvokePattern().Invoke()
        except Exception as exc:
            print("Invoke fehlgeschlagen, Fallback Click:", exc, flush=True)
            save_btn.Click(simulateMove=False)
        time.sleep(2)

        # Pruefen, ob die Fehlermeldung sichtbar ist — inkl. Textinhalt der
        # untergeordneten Elemente (die Meldung steckt nicht im HelpText des Banners).
        error_element = root.Control(Name="ErrorMessage", searchDepth=30)
        if error_element.Exists(4):
            texts = []
            for child in error_element.GetChildren():
                texts.append(f"{child.ControlTypeName}:{child.Name}")
                for grandchild in child.GetChildren():
                    texts.append(f"  {grandchild.ControlTypeName}:{grandchild.Name}")
            print("ErrorMessage sichtbar. Inhalt:", " | ".join(texts), flush=True)
        else:
            print("WARNUNG: ErrorMessage-Element nicht gefunden", flush=True)

        # Mehrere Captures mit leicht unterschiedlichem Timing.
        cur = [w for w in enum_windows() if w[0] == hwnd]
        cur_box = cur[0][2] if cur else box
        for i in range(1, 4):
            foreground(hwnd)
            time.sleep(0.4)
            capture(cur_box, os.path.join(RAW, f"validation-error-{i:02d}.png"))

        return 0
    finally:
        try:
            proc.terminate()
            proc.wait(timeout=10)
            print("app terminated", flush=True)
        except Exception as exc:
            print("terminate failed:", exc, flush=True)
        # Software-Rendering-Einstellung wieder entfernen.
        try:
            import winreg
            key = winreg.OpenKey(winreg.HKEY_CURRENT_USER, avalon_key_path, 0, winreg.KEY_SET_VALUE)
            try:
                winreg.DeleteValue(key, "DisableHWAcceleration")
                print("software rendering wieder entfernt", flush=True)
            except FileNotFoundError:
                pass
            key.Close()
        except Exception as exc:
            print("WARNUNG: Software-Rendering konnte nicht entfernt werden:", exc, flush=True)


if __name__ == "__main__":
    sys.exit(main())
