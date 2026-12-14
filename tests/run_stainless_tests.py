"""Background native material capture, local mock Jimeng and single-layer return."""
from pathlib import Path
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import base64, hashlib, json, shutil, subprocess, threading, time, uuid
from mock_api import IMAGE
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results'/('stainless-'+uuid.uuid4().hex[:8])
OUT.mkdir()
for p in (ROOT/'dist/AI-Fill').iterdir():
    if p.suffix in ('.exe','.dll'): shutil.copy2(p,OUT/p.name)
shutil.copytree(ROOT/'presets',OUT/'presets')
definition=json.loads((OUT/'presets/stainless/workflow.json').read_text('utf-8'))
assert hashlib.sha256((OUT/'presets/stainless/SKILL.md').read_bytes()).hexdigest()==definition['sourceSha256']
requests=[]
arrivals=[]
barrier=threading.Barrier(4)
class API(BaseHTTPRequestHandler):
    def log_message(self,*args):pass
    def do_POST(self):
        data=json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        requests.append(data)
        arrivals.append(time.monotonic())
        # No image is returned until all four requests have reached real HTTP.
        # Serial generation or the Framework's default two connections fails.
        try: barrier.wait(timeout=12)
        except threading.BrokenBarrierError:
            self.send_error(504,'All four requests were not submitted concurrently');return
        payload=json.dumps({'data':[{'b64_json':base64.b64encode(IMAGE).decode()}]}).encode()
        self.send_response(200);self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(payload)));self.end_headers();self.wfile.write(payload)
server=ThreadingHTTPServer(('127.0.0.1',0),API)
threading.Thread(target=server.serve_forever,daemon=True).start()
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll',str(OUT/'PSAIFill.exe')]
exe=OUT/'StainlessWorkflowTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(ROOT/'tests/StainlessWorkflowTests.cs')],check=True)
try:
    subprocess.run([str(exe),str(OUT/'profile'),f'http://127.0.0.1:{server.server_port}/v1'],check=True,timeout=120)
    assert len(requests)==4
    for data in requests:
        assert data['model']=='seedream-5-pro' and data['size']=='2K' and data['sequential_image_generation']=='disabled'
        assert len(data['image'])==2 and any(v['label'] in data['prompt'] for v in definition['variants']) and 'n' not in data
    assert len({data['prompt'] for data in requests})==4
    print(f'PASS: all four distinct Jimeng requests reached HTTP before any response; arrival spread {max(arrivals)-min(arrivals):.3f}s; original and selection mask included; no provider API used')
    print('Artifacts:',OUT)
finally: server.shutdown()
