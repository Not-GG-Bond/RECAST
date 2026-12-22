"""Real loopback HTTP concurrency barrier; never contacts a provider or Photoshop."""
import sys,base64,json,re,shutil,subprocess,threading,time
from pathlib import Path
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
from mock_api import IMAGE
ROOT=Path(__file__).resolve().parents[1];OUT=ROOT/'test-results'/'parallel-api';OUT.mkdir(exist_ok=True)
groups={};lock=threading.Lock();errors=[]
class Handler(BaseHTTPRequestHandler):
    def log_message(self,*args):pass
    def do_POST(self):
        raw=self.rfile.read(int(self.headers['Content-Length']))
        model='gemini-nano-banana-2.1' if ':generateContent' in self.path else 'seedream-5-pro' if b'"seedream-5-pro"' in raw else 'image-test'
        match=re.search(rb'parallel-(\d)',raw);index=int(match[1]) if match else 0
        with lock:
            group=groups.setdefault(model,{'started':set(),'times':[],'ready':threading.Event()});group['started'].add(index);group['times'].append(time.monotonic())
            if len(group['started'])==4:group['ready'].set()
        ok=group['ready'].wait(6)
        if not ok:errors.append(model+': fewer than four simultaneous requests')
        if ok:time.sleep({2:0,4:.35,1:.7,3:1.05}[index])
        b64=base64.b64encode(IMAGE).decode()
        data={'candidates':[{'content':{'parts':[{'inlineData':{'mimeType':'image/png','data':b64}}]}}]} if model.startswith('gemini') else {'data':[{'b64_json':b64}]}
        body=json.dumps(data if ok else {'error':{'message':'four-request barrier timed out'}}).encode()
        self.send_response(200 if ok else 500);self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(body)));self.end_headers();self.wfile.write(body)
server=ThreadingHTTPServer(('127.0.0.1',0),Handler);threading.Thread(target=server.serve_forever,daemon=True).start()
fixture=OUT/'image.txt';fixture.write_text('data:image/png;base64,'+base64.b64encode(IMAGE).decode())
exe=OUT/'ParallelApiTests.exe';release=Path(sys.argv[1]) if len(sys.argv)>1 else ROOT/'dist/AI-Fill'
shutil.copy2(release/'RECAST.exe',OUT/'RECAST.exe')
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Net.Http.dll',str(release/'RECAST.exe')]
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+x for x in refs]+[str(ROOT/'tests/ParallelApiTests.cs')],check=True)
try:
    subprocess.run([str(exe),f'http://127.0.0.1:{server.server_port}/v1',str(fixture)],check=True,timeout=35)
    assert not errors,errors
    assert len(groups)==3
    for model,group in groups.items():
        assert group['started']=={1,2,3,4}
        print(f'PASS: {model} server received all four requests before releasing any image; submit spread {max(group["times"])-min(group["times"]):.3f}s')
finally:server.shutdown()
