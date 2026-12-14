"""Native Photoshop UXP lifecycle stress test against synthetic localhost data.

Run only after the real AI Fill host has been stopped and the installed panel
has been updated. This does not stop/start the host, install anything, open an
image, call a paid provider, or read/change user documents. The helper changes
only the target panel's visibility and restores its initial visible state.
"""
import argparse
import base64
import binascii
from collections import Counter
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import shutil
import struct
import subprocess
import threading
import time
import zlib


ROOT = Path(__file__).resolve().parents[1]


def png(color):
    width, height = 128, 88
    raw = b"".join(b"\x00" + bytes(color) * width for _ in range(height))
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", binascii.crc32(kind + data) & 0xffffffff)
    data = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")
    return "data:image/png;base64," + base64.b64encode(data).decode("ascii")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assembly", type=Path, default=ROOT / "dist/AI-Fill/PSAIFill.exe")
    parser.add_argument("--plugin-id", default="com.local.psaifill.properties")
    parser.add_argument("--panel-id", default="ai-fill-properties")
    parser.add_argument("--cycles", type=int, default=32)
    parser.add_argument("--dwell-ms", type=int, default=1500)
    parser.add_argument("--output", type=Path, default=ROOT / "test-results/properties-native-lifecycle")
    args = parser.parse_args()
    if args.cycles < 1 or args.dwell_ms < 300:
        parser.error("cycles must be positive and dwell must be at least 300 ms")
    args.output.mkdir(parents=True, exist_ok=True)
    # Bind first. An existing production host causes a clean abort before COM.
    counts, stages, revisions, lock = Counter(), Counter(), Counter(), threading.Lock()
    thumbs = [png(c) for c in ((47, 99, 189), (33, 142, 99), (220, 114, 20), (126, 72, 179), (42, 42, 48))]

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *_):
            pass
        def reply(self, value, status=200):
            body = json.dumps(value, ensure_ascii=False).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            origin = self.headers.get("Origin")
            if origin:
                self.send_header("Access-Control-Allow-Origin", origin)
                self.send_header("Access-Control-Allow-Methods", "GET, POST, OPTIONS")
                self.send_header("Access-Control-Allow-Headers", "Content-Type, X-AI-Fill-Panel")
            self.end_headers()
            self.wfile.write(body)
        def do_OPTIONS(self):
            self.reply({"ok": True})
        def do_GET(self):
            with lock:
                counts[self.path] += 1
                serial = counts[self.path]
            if self.path == "/v1/health":
                self.reply({"ok": True, "version": "0.3.44-native-fixture", "protocol": 1, "uiAppearance": "ios", "uiTheme": "light" if serial % 4 < 2 else "dark", "activity": {"busy": True}})
            else:
                self.reply({"ok": False, "error": "No provider endpoint in native fixture"}, 404)
        def do_POST(self):
            raw = self.rfile.read(min(int(self.headers.get("Content-Length", "0")), 65536))
            try:
                request = json.loads(raw)
            except (ValueError, UnicodeDecodeError):
                request = {}
            with lock:
                counts[self.path] += 1
                revisions[str(request.get("panelRevision", "missing"))] += 1
                serial = counts[self.path]
            if self.path == "/v1/context":
                self.reply({"ok": True, "value": {"busyBatch": True}})
                return
            if self.path != "/v1/view":
                self.reply({"ok": False, "error": "Selection and generation are disabled in native fixture"}, 404)
                return
            stage = (serial - 1) % 6
            with lock:
                stages[stage] += 1
            # Arrival order deliberately differs from slot number.
            order = [2, 4, 1, 3]
            available = order[:min(stage, 4)]
            items = [{"id": "native-synthetic-" + str(number), "number": number, "label": "原生测试方案 " + str(number), "selected": bool(available and number == available[0]), "pending": number not in available, "unavailable": False, "thumbnail": thumbs[number - 1] if number in available else thumbs[4]} for number in order]
            if stage == 0:
                items = []
            elif stage == 5:
                items.reverse()
            view = {"matched": True, "context": None, "layerName": "AI Fill 原生绘制测试（未修改文档）", "instruction": "四个固定卡片：乱序增量到达与明暗切换", "total": 4, "items": items, "canSelect": False, "hint": "仅本机合成数据，无模型请求", "uiAppearance": "ios", "uiTheme": "light" if stage % 2 else "dark"}
            self.reply({"ok": True, "value": view})

    server = ThreadingHTTPServer(("127.0.0.1", 34867), Handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    dumpdir = Path.home() / "AppData/Local/CrashDumps"
    before = {str(p): (p.stat().st_size, p.stat().st_mtime_ns) for p in dumpdir.glob("Photoshop.exe*.dmp")}
    # Place the helper beside a private copy of the current host assembly so the
    # CLR cannot accidentally resolve another revision from prior test output.
    shutil.copy2(args.assembly, args.output / "PSAIFill.exe")
    helper = args.output / "PropertiesNativeLifecycleTests.exe"
    command = ["C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe", "/nologo", "/platform:x64", "/out:" + str(helper), "/r:System.dll", "/r:System.Core.dll", "/r:" + str(args.output / "PSAIFill.exe"), str(ROOT / "tests/PropertiesNativeLifecycleTests.cs")]
    report_path = args.output / "native-panel-report.json"
    helper_code = None
    started = time.time()
    try:
        compiled = subprocess.run(command, capture_output=True, text=True)
        if compiled.returncode:
            raise RuntimeError("Native helper compilation failed:\n" + compiled.stdout + compiled.stderr)
        with (args.output / "native-panel-events.jsonl").open("w", encoding="utf-8") as log:
            completed = subprocess.run([str(helper), str(args.output / "PSAIFill.exe"), args.plugin_id, args.panel_id, str(args.cycles), str(args.dwell_ms), str(report_path)], stdout=log, stderr=subprocess.STDOUT, timeout=args.cycles * (args.dwell_ms / 1000 + 8) + 90)
            helper_code = completed.returncode
    finally:
        server.shutdown()
        server.server_close()
        thread.join(timeout=5)
        after = {str(p): (p.stat().st_size, p.stat().st_mtime_ns) for p in dumpdir.glob("Photoshop.exe*.dmp")}
        changed_dumps = [path for path, stamp in after.items() if before.get(path) != stamp]
        revision_ok = revisions["paged-cards-0145"] > 0 and set(revisions) == {"paged-cards-0145"}
        summary = {"helperExitCode": helper_code, "elapsedSeconds": round(time.time() - started, 2), "requests": dict(counts), "stages": dict(stages), "panelRevisions": dict(revisions), "changedPhotoshopDumps": changed_dumps, "nativeReport": str(report_path), "passed": helper_code == 0 and not changed_dumps and counts["/v1/view"] >= args.cycles and len(stages) == 6 and revision_ok}
        (args.output / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps(summary, ensure_ascii=False, indent=2))
    raise SystemExit(0 if summary["passed"] else 1)


if __name__ == "__main__":
    main()
