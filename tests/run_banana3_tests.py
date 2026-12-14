"""Compile current host; actual loopback HTTP only. No PS, windows or provider generation."""
import base64,io,json,subprocess,threading,sys,os
from pathlib import Path
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
from PIL import Image

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results/banana3-0156';OUT.mkdir(parents=True,exist_ok=True)
errors=[];requests=[]
buffer=io.BytesIO();Image.new('RGB',(301,197),'coral').save(buffer,format='PNG')
encoded=base64.b64encode(buffer.getvalue()).decode()
class Handler(BaseHTTPRequestHandler):
    def log_message(self,*args):pass
    def do_POST(self):
        try:
            data=json.loads(self.rfile.read(int(self.headers['Content-Length'])))
            assert self.path=='/v1beta/models/gemini-nano-banana-3:generateContent'
            assert self.headers.get('x-goog-api-key')=='banana3-fixture-key'
            assert not self.headers.get('Authorization')
            assert data['customGateway']=='keep'
            config=data['generationConfig'];assert config['temperature']==.4
            assert config['responseModalities']==['TEXT','IMAGE']
            parts=data['contents'][0]['parts'];prompt=parts[0]['text']
            images=[p['inlineData'] for p in parts if 'inlineData' in p]
            if 'studio-test' in prompt:
                assert prompt.startswith('Decompose this image') and len(images)==1
                assert 'Photoshop 局部图像编辑' not in prompt
            if 'masked-edit' in prompt:
                assert len(images)==3
                mask=Image.open(io.BytesIO(base64.b64decode(images[-1]['data']))).convert('RGB')
                assert mask.getpixel((0,0))==(255,255,255) and mask.getpixel((2,1))==(255,255,255)
                assert mask.getpixel((1,1))==(0,0,0)
                assert config['imageConfig']=={'aspectRatio':'3:2','imageSize':'1K'}
            if 'explicit-tier' in prompt:
                assert len(images)==1 and 'rectangle coordinates' in prompt
                assert config['imageConfig']['imageSize']=='4K'
            requests.append({'path':self.path,'imageCount':len(images),'imageConfig':config.get('imageConfig'),'kind':('batch' if 'batch-' in prompt else 'masked' if 'masked-edit' in prompt else 'other')})
            response={'candidates':[{'finishReason':'SAFETY'}]} if 'no-image' in prompt else {'candidates':[{'content':{'parts':[{'thought':True,'text':'hidden'},{'inline_data':{'mime_type':'image/png','data':encoded}}]}}]}
            status=200
        except Exception as e:
            errors.append(repr(e));response={'error':{'message':'loopback assertion failed'}};status=400
        body=json.dumps(response).encode();self.send_response(status);self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(body)));self.end_headers();self.wfile.write(body)

refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
deps=Path(os.environ.get('RECAST_TEST_DEPS',ROOT/'.deps'))
refs += [str(deps/'webview2/lib/net462'/x) for x in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
def compile_run(name,args):
    exe=OUT/(name+'.exe')
    command=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:'+name,'/out:'+str(exe)]+['/r:'+r for r in refs]+[str(p) for p in (ROOT/'host').glob('*.cs')]+[str(ROOT/'tests'/(name+'.cs'))]
    result=subprocess.run(command,capture_output=True);(OUT/(name+'-compile.log')).write_bytes(result.stdout+result.stderr);result.check_returncode()
    result=subprocess.run([str(exe)]+args,capture_output=True,timeout=35);(OUT/(name+'.log')).write_bytes(result.stdout+result.stderr)
    print(name+': '+str(result.stdout.count(b'PASS:'))+' PASS, exit '+str(result.returncode));result.check_returncode()
compat='--api-compat-only' in sys.argv
if compat:
    from mock_api import Handler,IMAGE,REFERENCE_A,REFERENCE_B
server=ThreadingHTTPServer(('127.0.0.1',0),Handler);threading.Thread(target=server.serve_forever,daemon=True).start()
try:
    if compat:
        fixtures=[]
        for name,data in [('base',IMAGE),('ref-a',REFERENCE_A),('ref-b',REFERENCE_B)]:
            path=OUT/(name+'.txt');path.write_text('data:image/png;base64,'+base64.b64encode(data).decode());fixtures.append(str(path))
        compile_run('ApiTests',[f'http://127.0.0.1:{server.server_port}/v1']+fixtures)
    else:
        compile_run('Banana3Tests',[f'http://127.0.0.1:{server.server_port}/v1'])
        assert not errors,errors
        assert len(requests)==6 and sum(r['kind']=='batch' for r in requests)==2,requests
        (OUT/'http-requests.json').write_text(json.dumps(requests,indent=2),encoding='utf-8')
        compile_run('GenerationPlanTests',[])
finally:server.shutdown()
