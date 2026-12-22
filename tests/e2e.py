"""Runs the published plugin the way Subtitle Edit does: request.json in, response.json out.

  python tests/e2e.py path/to/SubLingo            against a stand-in service on this machine
  python tests/e2e.py path/to/SubLingo --live     against sublingo.cc (3 lines, counted as a self-test)
  python tests/e2e.py path/to/SubLingo --window   opens the real window, checks it stays up, closes it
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

LINES = ["Good morning.", "<i>See you tomorrow,\r\nmy friend.</i>", "1984"]


class Service(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        assert self.headers["x-sl-ref"] == "subtitle-edit", self.headers
        answer = json.dumps({"translated": ["[" + body["to"] + "] " + t for t in body["texts"]]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(answer)))
        self.end_headers()
        self.wfile.write(answer)

    def log_message(self, *args):
        pass


def request(folder, kind):
    paragraphs = [
        {"startMs": 1000 + 2000 * i, "endMs": 2500 + 2000 * i, "text": t, "style": "Default", "layer": 0, "isComment": False}
        for i, t in enumerate(LINES)
    ]
    path = folder / "request.json"
    path.write_text(json.dumps({
        "apiVersion": 1,
        "requestType": kind,
        "responseFilePath": str(folder / "response.json"),
        "tempDirectory": str(folder),
        "subtitle": {"format": "SubRip", "fileName": "a.srt", "paragraphs": paragraphs},
        "selectedIndices": [0],
        "uiLanguage": "Spanish",
        "theme": "Dark",
        "themeColors": {"isDark": True, "backgroundColor": "#FF212121"},
        "seVersion": "5.5.0",
        "settings": {"language": "Spanish", "mode": "Replace"} if kind == "batch" else None,
    }), encoding="utf-8")
    return path, paragraphs


def main():
    program = str(pathlib.Path(sys.argv[1]).resolve())
    mode = sys.argv[2] if len(sys.argv) > 2 else ""
    env = dict(os.environ)
    with tempfile.TemporaryDirectory() as name:
        folder = pathlib.Path(name)
        path, before = request(folder, "run" if mode == "--window" else "batch")
        if mode == "--window":
            running = subprocess.Popen([program, str(path)], env=env)
            time.sleep(12)
            assert running.poll() is None, f"the window closed by itself, exit code {running.returncode}"
            if len(sys.argv) > 3:
                subprocess.run(sys.argv[3:], check=True)
            running.kill()
            running.wait()
            print("window stayed open")
            return

        if mode == "--live":
            env["SUBLINGO_REF"] = "subtitle-edit-selftest"
        else:
            server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Service)
            threading.Thread(target=server.serve_forever, daemon=True).start()
            env["SUBLINGO_API"] = f"http://127.0.0.1:{server.server_port}/api/translate"
        done = subprocess.run([program, str(path)], env=env, timeout=120)
        assert done.returncode == 0, done.returncode
        response = json.loads((folder / "response.json").read_text(encoding="utf-8"))
        assert response["status"] == "ok", response
        after = response["subtitle"]["paragraphs"]
        assert [{**p, "text": ""} for p in after] == [{**p, "text": ""} for p in before], "only the text may change"
        assert after[2]["text"] == "1984"
        if mode == "--live":
            assert after[0]["text"] != LINES[0] and "<i>" in after[1]["text"], after
        else:
            assert after[0]["text"] == "[Spanish] Good morning."
            assert after[1]["text"] == "[Spanish] <i>See you tomorrow,\r\nmy friend.</i>"
        print(json.dumps([p["text"] for p in after], ensure_ascii=True))


if __name__ == "__main__":
    main()
