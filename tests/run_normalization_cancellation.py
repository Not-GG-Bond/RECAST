"""Actual production method; substitute only browser Post and 60s timer duration."""
from pathlib import Path
import hashlib,json,shutil,subprocess,uuid
ROOT=Path(__file__).resolve().parents[1]
OUT=Path('D:/AI-Fill-build-cache/compose-responsiveness-0192')/('host-cancel-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
source=(ROOT/'host/Program.cs').read_text('utf8');marker='    void Post(object value) {';start=source.index(marker);left=source.index('{',start);depth=1;end=left+1
while depth:
    depth+=(source[end]=='{')-(source[end]=='}');end+=1
source=source[:left+1]+' NormalizationPostBoundary.Send(value); '+source[end-1:]
assert source.count('Task.Delay(60000,wait.Token)')==1
source=source.replace('Task.Delay(60000,wait.Token)','Task.Delay(200,wait.Token)')
modified=OUT/'Program.browser-boundary.cs';modified.write_text(source,'utf8')
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
for name in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:
    p=ROOT/'.deps/webview2/lib/net462'/name;refs.append(str(p));shutil.copy2(p,OUT/name)
sources=sorted((ROOT/'host').glob('*.cs'))+[ROOT/'tests/NormalizationCancellationTests.cs']
(OUT/'inputs.json').write_text(json.dumps({str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources+[Path(__file__)]},indent=2),'utf8')
(OUT/'boundary.json').write_text(json.dumps({'Post':'replaced with capture/fault boundary','timeoutMs':200,'productionTimeoutMs':60000,'ProcessImages':'otherwise unchanged','Photoshop':False,'MainOrFormConstructor':False},indent=2),'utf8')
exe=OUT/'NormalizationCancellationTests.exe'
args=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:NormalizationCancellationTests','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(modified if p.name=='Program.cs' else p) for p in sources]
r=subprocess.run(args,capture_output=True);(OUT/'compile.log').write_bytes(r.stdout+r.stderr)
print((r.stdout+r.stderr).decode('utf8','replace'));r.check_returncode()
r=subprocess.run([str(exe),str(OUT/'profile')],capture_output=True,timeout=15);(OUT/'checks.log').write_bytes(r.stdout+r.stderr)
print((r.stdout+r.stderr).decode('utf8','replace'));print(OUT);r.check_returncode()
