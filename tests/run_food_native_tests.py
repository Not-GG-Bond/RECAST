"""Native food regression using synthetic docs and a strictly loopback API.

The host PNG results are injected after the provider stage, as in stainless
integration tests. WebView alpha/geometry composition has separate coverage.
Use --compile-only to prepare without accessing a running Photoshop session.
"""
print('SKIP: the food-retouch skill was removed; its historical native fixtures are retained for reference only.')
raise SystemExit(0)

from pathlib import Path
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import argparse
import base64
import hashlib
import json
import re
import shutil
import subprocess
import threading
import time
import uuid
from mock_api import png

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--compile-only', action='store_true')
args = parser.parse_args()
OUT = ROOT / 'test-results' / ('food-native-' + uuid.uuid4().hex[:8])
OUT.mkdir()
for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
    shutil.copy2(ROOT / 'dist/AI-Fill' / name, OUT / name)
shutil.copytree(ROOT / 'presets', OUT / 'presets')
definition = json.loads((OUT / 'presets/food/workflow.json').read_text('utf-8'))
assert hashlib.sha256((OUT / 'presets/food/SKILL.md').read_bytes()).hexdigest() == definition['sourceSha256']
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Net.Http.dll', 'System.Web.Extensions.dll', str(OUT / 'PSAIFill.exe')]
exe = OUT / 'FoodWorkflowNativeTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64', '/out:' + str(exe)] + ['/r:' + value for value in refs] + [str(ROOT / 'tests/FoodWorkflowNativeTests.cs')], check=True)
if args.compile_only:
    print('PASS: food native helper compiled; no Photoshop or network access performed')
    print('Artifacts:', OUT)
    raise SystemExit(0)

requests = []
placements = []
arrivals = []
responses = []
barrier = threading.Barrier(3)
first_placed = threading.Event()
lock = threading.Lock()


class API(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def do_GET(self):
        match = re.fullmatch(r'/v1/placed\?variant=([123])', self.path)
        if not match:
            self.send_error(404)
            return
        number = int(match[1])
        with lock:
            placements.append(number)
        if number == 2:
            first_placed.set()
        self.send_response(200)
        self.send_header('Content-Length', '2')
        self.end_headers()
        self.wfile.write(b'ok')

    def do_POST(self):
        if self.path != '/v1beta/models/gemini-nano-banana-2.1:generateContent':
            self.send_error(404)
            return
        data = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        parts = data['contents'][0]['parts']
        prompt = '\n'.join(part.get('text', '') for part in parts)
        match = re.search(r'\[local-native-candidate:([123])\]', prompt)
        if not match:
            self.send_error(400)
            return
        number = int(match[1])
        with lock:
            requests.append(data)
            arrivals.append(time.monotonic())
        try:
            barrier.wait(timeout=15)
        except threading.BrokenBarrierError:
            self.send_error(504, 'Three food requests did not arrive concurrently')
            return
        if number != 2 and not first_placed.wait(timeout=45):
            self.send_error(504, 'First food result was not progressively placed')
            return
        if number == 1:
            time.sleep(.15)
        payload = json.dumps({'candidates': [{'content': {'role': 'model', 'parts': [{'inlineData': {'mimeType': 'image/png', 'data': base64.b64encode(png(256, 128, number)).decode()}}]}, 'finishReason': 'STOP'}]}).encode()
        self.send_response(200)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)
        with lock:
            responses.append(number)


server = ThreadingHTTPServer(('127.0.0.1', 0), API)
threading.Thread(target=server.serve_forever, daemon=True).start()
try:
    subprocess.run([str(exe), str(OUT / 'profile'), f'http://127.0.0.1:{server.server_port}/v1'], check=True, timeout=140)
    assert len(requests) == 3
    for data in requests:
        assert data['generationConfig']['imageConfig']['imageSize'] == '4K'
        assert data['generationConfig']['imageConfig']['aspectRatio'] == '16:9'
        assert data['generationConfig']['responseModalities'] == ['TEXT', 'IMAGE']
        assert 'n' not in data and 'size' not in data and 'model' not in data
        parts = data['contents'][0]['parts']
        assert len([part for part in parts if 'inlineData' in part]) == 2
        assert all(part['inlineData']['mimeType'] == 'image/png' for part in parts if 'inlineData' in part)
        prompt = '\n'.join(part.get('text', '') for part in parts)
        assert '食材影像真实修复 V2' in prompt and '本次用户选择全图' in prompt
        assert '锅柄' in prompt and '牛排去塑料感' in prompt
        assert '最后一张图片仅为选区示意蒙版' in prompt
    assert len(placements) == 3 and placements[0] == responses[0] == 2
    summary = {'requests': 3, 'arrivalSpreadSeconds': round(max(arrivals) - min(arrivals), 4), 'responseOrder': responses, 'placementOrder': placements, 'firstResultPlacedBeforeSiblingsReleased': True, 'paidProviderUsed': False}
    (OUT / 'summary.json').write_text(json.dumps(summary, indent=2), encoding='utf-8')
    print('PASS: all three food requests arrived before any response; real candidate 2 placement released its siblings')
    print(json.dumps(summary))
    print('LIMIT: synthetic provider result injection; WebView composition and actual food quality require their separate checks')
    print('Artifacts:', OUT)
finally:
    first_placed.set()
    server.shutdown()
    server.server_close()
