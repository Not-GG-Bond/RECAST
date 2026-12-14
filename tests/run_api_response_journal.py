"""Reproduce output durability gap at actual production methods, UI boundary only."""
from pathlib import Path
import hashlib,json,subprocess,shutil,uuid
root=Path(__file__).resolve().parents[1]
out=Path('D:/AI-Fill-build-cache/direct-response-durability')/('fixed-'+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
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
modified=out/'Program.ui-boundary.cs';modified.write_text(source,'utf8')
sources=sorted((root/'host').glob('*.cs'))+[root/'tests/ApiResponseJournalTests.cs']
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:
    p=root/'.deps/webview2/lib/net462'/n;refs.append(str(p));shutil.copy2(p,out/n)
(out/'inputs.json').write_text(json.dumps({str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources+[Path(__file__)]},indent=2),'utf8')
exe=out/'ApiResponseJournalTests.exe'
cmd=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:ApiResponseJournalTests','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(modified if p.name=='Program.cs' else p) for p in sources]
r=subprocess.run(cmd,capture_output=True);(out/'compile.log').write_bytes(r.stdout+r.stderr);print(r.stdout.decode('gbk','replace'));r.check_returncode()
r=subprocess.run([str(exe),str(out/'profile')],capture_output=True,timeout=15);(out/'review.log').write_bytes(r.stdout+r.stderr);print(r.stdout.decode('utf8','replace'));print(out);r.check_returncode()
