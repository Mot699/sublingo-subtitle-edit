"""Installs the plugin in a real, portable Subtitle Edit, starts it by its shortcut and checks the saved file.

  python tests/host_windows.py <unpacked Subtitle Edit> <SubLingo-win-x64.zip> <screenshot folder>
"""
import http.server
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import threading
import time
import zipfile

from PIL import ImageGrab
from pywinauto import Desktop
from pywinauto.keyboard import send_keys

from e2e import Service

SRT = "1\n00:00:01,000 --> 00:00:03,000\nGood morning.\n\n2\n00:00:04,000 --> 00:00:06,000\n<i>See you tomorrow,\nmy friend.</i>\n\n3\n00:00:07,000 --> 00:00:08,000\n1984\n"


def main():
    program = next(pathlib.Path(sys.argv[1]).rglob("SubtitleEdit.exe")).resolve()
    shots = pathlib.Path(sys.argv[3])
    shots.mkdir(parents=True, exist_ok=True)
    data = program.parent
    zipfile.ZipFile(sys.argv[2]).extractall(data / "Plugins")
    manifest = data / "Plugins" / "SubLingo" / "plugin.json"
    plugin = json.loads(manifest.read_text(encoding="utf-8"))
    plugin["shortcut"] = "Control+Shift+F9"
    manifest.write_text(json.dumps(plugin), encoding="utf-8")
    # On the first start Subtitle Edit looks for its video player and then asks to download FFmpeg.
    # Naming the player that came with it skips that.
    player = next(data.rglob("libmpv*.dll"), program)
    (data / "Settings.json").write_text(json.dumps({
        "Appearance": {"ShowPluginsMenu": True},
        "General": {"LibMpvPath": str(player)},
        "Plugins": {"ApplyToLines": "All"},
    }), encoding="utf-8")

    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Service)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    env = {**os.environ, "SUBLINGO_API": f"http://127.0.0.1:{server.server_port}/api/translate"}
    subtitle = pathlib.Path(tempfile.mkdtemp()) / "episode.srt"
    subtitle.write_text(SRT, encoding="utf-8")

    running = subprocess.Popen([str(program), str(subtitle)], env=env)
    try:
        main_window = Desktop(backend="uia").window(title_re=".*episode.*")
        main_window.wait("visible", timeout=90)
        time.sleep(5)
        ImageGrab.grab().save(shots / "1-loaded.png")
        main_window.set_focus()
        send_keys("^+{F9}")
        window = Desktop(backend="uia").window(title="SubLingo Translate")
        window.wait("visible", timeout=60)
        time.sleep(2)
        ImageGrab.grab().save(shots / "2-plugin.png")
        window.set_focus()
        send_keys("{ENTER}")
        window.wait_not("exists", timeout=60)
        time.sleep(3)
        ImageGrab.grab().save(shots / "3-translated.png")
        main_window.set_focus()
        send_keys("^s")
        time.sleep(3)
        ImageGrab.grab().save(shots / "4-saved.png")
    except Exception:
        ImageGrab.grab().save(shots / "failed.png")
        raise
    finally:
        running.kill()

    saved = subtitle.read_text(encoding="utf-8-sig").replace("\r\n", "\n")
    print(saved)
    assert "[English] Good morning." in saved
    assert "[English] <i>See you tomorrow,\nmy friend.</i>" in saved
    assert "\n1984" in saved
    assert "00:00:04,000 --> 00:00:06,000" in saved


main()
