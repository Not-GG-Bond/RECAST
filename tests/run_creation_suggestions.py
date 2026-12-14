"""Actual window/planner-request boundary, synthetic provider and PS capture."""
from pathlib import Path
import hashlib,json,shutil,subprocess,sys,uuid
ROOT=Path(__file__).resolve().parents[1]
OUT=Path('D:/AI-Fill-build-cache/creation-suggestion-0188')/('logic-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:
    p=ROOT/'.deps/webview2/lib/net462'/n;refs.append(str(p));shutil.copy2(p,OUT/n)
sources=sorted((ROOT/'host').glob('*.cs'))
test=ROOT/'tests/CreationSuggestionTests.cs'
assembly=Path(sys.argv[1]) if len(sys.argv)>1 else None
exe=OUT/'CreationSuggestionTests.exe'
args=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:CreationSuggestionTests','/out:'+str(exe)]+['/r:'+r for r in refs]
if assembly:
    shutil.copy2(assembly,OUT/'PSAIFill.exe');args+=['/r:'+str(OUT/'PSAIFill.exe'),str(test)]
else: args+=list(map(str,sources))+[str(test)]
(OUT/'inputs.json').write_text(json.dumps({str(p.relative_to(ROOT)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources+[test]},indent=2),'utf8')
r=subprocess.run(args,capture_output=True);(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe),str(OUT/'profile')],capture_output=True,timeout=40);(OUT/'checks.log').write_bytes(r.stdout+r.stderr)
print((r.stdout+r.stderr).decode('utf8','replace'));print('ARTIFACTS:',OUT);r.check_returncode()
