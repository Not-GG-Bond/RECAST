"""Interactive PS regression, isolated document/profile and delayed loopback API."""
from pathlib import Path
import base64
import os
import sys
import json
import shutil
import subprocess
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from mock_api import IMAGE

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results'/'host-workflow'
OUT.mkdir(parents=True,exist_ok=True)
shutil.copytree(ROOT/'dist'/'AI-Fill',OUT,dirs_exist_ok=True)
requests=[]
three_requests=[]
request_lock=threading.Lock()
class API(BaseHTTPRequestHandler):
    def log_message(self,*args):pass
    def do_POST(self):
        body=self.rfile.read(int(self.headers['Content-Length']))
        assert self.path=='/v1/images/edits' and b'selection-mask.png' in body and b'reference-0.png' in body
        with request_lock:
            requests.append(self.path)
            ordinal=len(requests)
            if b'three variant test prompt' in body:three_requests.append(self.path)
        # Hold the final response until the earlier variants have really loaded
        # in Photoshop. Fixed delays can expire during slow native PSD writes,
        # falsely reporting that incremental loading did not occur.
        if ordinal in (5, 11):
            expected_ready = 4 if ordinal == 5 else 9
            deadline = time.monotonic() + 70
            while time.monotonic() < deadline:
                try:
                    results = json.loads((profile/'results.json').read_text(encoding='utf-8-sig'))
                    if sum(not item.get('pending', item.get('Pending', False)) for item in results) >= expected_ready:
                        time.sleep(1)
                        break
                except (FileNotFoundError, PermissionError, json.JSONDecodeError):
                    pass
                time.sleep(0.1)
            else:
                raise AssertionError('Earlier variants did not load before the final response')
        else:
            time.sleep(2.5 + (ordinal-2)*2 if 2 <= ordinal <= 4 else 2.5)
        failed=b'failure test prompt' in body
        raw=json.dumps({'error':{'message':'isolated simulated failure'}} if failed else {'data':[{'b64_json':base64.b64encode(IMAGE).decode()}]}).encode()
        self.send_response(500 if failed else 200);self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(raw)));self.end_headers();self.wfile.write(raw)
server=ThreadingHTTPServer(('127.0.0.1',0),API)
threading.Thread(target=server.serve_forever,daemon=True).start()
profile=OUT/'profile'
profile.mkdir(exist_ok=True)
(profile/'settings.json').write_text(json.dumps({'baseUrl':f'http://127.0.0.1:{server.server_port}/v1','imageModel':'image-test','imageProtocol':'openai','textModel':'','refine':False,'sendMask':True,'extra':'{}'}))
(profile/'results.json').write_text('[]')
for name in ('panel.json','window.log'):
    file=profile/name
    if file.exists():file.unlink()
CSC='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
exe=OUT/'FillHostWorkflowTests.exe'
refs=['System.Net.Http.dll','System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll',str(OUT/'PSAIFill.exe'),str(OUT/'Microsoft.Web.WebView2.Core.dll'),str(OUT/'Microsoft.Web.WebView2.WinForms.dll')]
fake=OUT/'FakeCodexServer.exe'
subprocess.run([CSC,'/nologo','/platform:x64','/out:'+str(fake)]+['/r:'+r for r in refs]+[str(ROOT/'tests/FakeCodexServer.cs')],check=True)
(profile/'chat.json').write_text(json.dumps({'executable':str(fake),'messages':[]}))
subprocess.run([CSC,'/nologo','/platform:x64','/win32manifest:'+str(ROOT/'host'/'app.manifest'),'/out:'+str(exe)]+['/r:'+r for r in refs]+[str(ROOT/'tests'/'FillHostWorkflowTests.cs')],check=True)
try:
    env=os.environ.copy()
    if '--crop' in sys.argv:env['PSAIFILL_TEST_CROP']='1'
    if '--destroy-native' in sys.argv:env['PSAIFILL_TEST_DESTROY_NATIVE']='1'
    subprocess.run([str(exe),str(profile)],check=True,timeout=260,env=env)
    if '--destroy-native' in sys.argv:
        assert 1 <= len(requests) <= 5 and not three_requests, requests
        print('PASS: native destruction safely retires this isolated host; no provider API or real credentials used',flush=True)
    else:
        assert len(requests)==11,requests
        assert len(three_requests)==3,three_requests
        print('PASS: exactly eleven local image edit requests including one intentional failure and three streamed batch requests; no provider API or real credentials used',flush=True)
finally:server.shutdown()
