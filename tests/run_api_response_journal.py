"""Reproduce output durability gap at actual production methods, UI boundary only."""
from pathlib import Path
import hashlib,json,subprocess,shutil,uuid
root=Path(__file__).resolve().parents[1]
out=root/'test-results'/('fixed-'+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
source=(root/'host/Program.cs').read_text('utf8')
def replace_body(text,marker,body):
    start=text.index(marker);left=text.index('{',start);depth=1;end=left+1
    while depth:
        depth+=(text[end]=='{')-(text[end]=='}');end+=1
    return text[:left+1]+body+text[end-1:]
source=replace_body(source,'    void Post(object value) {',' DurabilityUiBoundary.Post(value); ')
source=replace_body(source,'    void Status(string text=null,string nextStage=null) {',' ')
source=replace_body(source,'    void Tick(object sender,EventArgs args) {',' ')
source=replace_body(source,'    void UpdateBridgeActivity(){',' ')
# The independent renderer now replaces the taskbar's old normalize bridge.
source=replace_body(source,'    async Task<ProcessedImages> ProcessImages(','''
        cancellation.ThrowIfCancellationRequested();
        string id=Guid.NewGuid().ToString("N");
        var t=normalizers[id]=new TaskCompletionSource<ProcessedImages>();
        try{using(cancellation.Register(()=>t.TrySetCanceled())){
            DurabilityUiBoundary.Post(new {normalizeId=id,operation=operation,images=images});return await t.Task;
        }}finally{normalizers.Remove(id);}
    ''')
modified=out/'Program.ui-boundary.cs';modified.write_text(source,'utf8')
sources=sorted((root/'host').glob('*.cs'))+[root/'tests/ApiResponseJournalTests.cs']
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:
    p=root/'.deps/webview2/lib/net462'/n;refs.append(str(p));shutil.copy2(p,out/n)
(out/'inputs.json').write_text(json.dumps({str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources+[Path(__file__)]},indent=2),'utf8')
exe=out/'ApiResponseJournalTests.exe'
cmd=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:ApiResponseJournalTests','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(modified if p.name=='Program.cs' else p) for p in sources]
r=subprocess.run(cmd,capture_output=True);(out/'compile.log').write_bytes(r.stdout+r.stderr);print(r.stdout.decode('gbk','replace'));r.check_returncode()
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
import threading,base64,os
hits=[]
class Fixture(BaseHTTPRequestHandler):
    def log_message(self,*args): pass
    def send_body(self,status,body,kind):
        self.send_response(status);self.send_header('Content-Type',kind);self.send_header('Content-Length',str(len(body)));self.end_headers();self.wfile.write(body)
    def do_POST(self):
        self.rfile.read(int(self.headers.get('Content-Length',0)))
        hits.append(('POST',bool(self.headers.get('Authorization'))))
        self.send_body(200,json.dumps({'data':[{'url':endpoint+'/file?sig=fixture-only'}]}).encode(),'application/json')
    def do_GET(self):
        hits.append(('GET',bool(self.headers.get('Authorization'))))
        if self.path!='/file?sig=fixture-only':return self.send_body(404,b'', 'text/plain')
        if len(hits)==2:return self.send_body(503,b'', 'text/plain')
        self.send_body(200,base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII='),'image/png')
with ThreadingHTTPServer(('127.0.0.1',0),Fixture) as server:
    endpoint='http://127.0.0.1:'+str(server.server_port)
    threading.Thread(target=server.serve_forever,daemon=True).start()
    try:r=subprocess.run([str(exe),str(out/'profile')],capture_output=True,timeout=35,env=dict(os.environ,RECAST_RECOVERY_TEST=endpoint))
    finally:server.shutdown()
(out/'review.log').write_bytes(r.stdout+r.stderr);print(r.stdout.decode('utf8','replace'));print(out);r.check_returncode()
assert hits==[('POST',True),('GET',False),('GET',False)],hits
print('PASS one submission, failed download, unauthenticated GET retry only')
