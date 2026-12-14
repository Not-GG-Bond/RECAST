"""Actual move Capture -> production prepare/compose. No PS, credentials or network."""
from pathlib import Path
import hashlib,json,shutil,subprocess,sys,uuid
sys.stdout.reconfigure(encoding='utf-8')
ROOT=Path(__file__).resolve().parents[1]
BASE=Path('D:/AI-Fill-build-cache/move-mask-0181')
OUT=BASE/(('baseline-' if '--baseline' in sys.argv else 'logic-')+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']+[str(ROOT/'.deps/webview2/lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
sources=sorted((ROOT/'host').glob('*.cs'))+[ROOT/'tests/MoveRepairMaskTests.cs']
if '--baseline' in sys.argv:sources=[BASE/'baseline/host/MoveRepairBridge.cs' if p==ROOT/'host/MoveRepairBridge.cs' else p for p in sources]
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
inputs={str(p.relative_to(ROOT)) if p.is_relative_to(ROOT) else str(p):sha(p) for p in sources}
exe=OUT/'MoveRepairMaskTests.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:MoveRepairMaskTests','/out:'+str(exe)]+['/r:'+r for r in refs]+list(map(str,sources)),capture_output=True)
(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe),str(OUT),str(BASE/'actual-session/c3cbd5154cd14191b849b69f2c8c2b4b')],capture_output=True,timeout=30)
(OUT/'checks.log').write_bytes(r.stdout+r.stderr);(OUT/'inputs.json').write_text(json.dumps(inputs,indent=2),'utf8')
print(r.stdout.decode('utf8','replace'));print(OUT,flush=True)
if '--baseline' in sys.argv:
    assert r.returncode and b'gray coverage becomes inverse alpha' in r.stdout,'Expected the known mask-contract failure'
    print('EXPECTED BASELINE FAILURE');sys.exit(0)
r.check_returncode()
launcher=(ROOT/'tests/run_reference_mentions_tests.py').read_text('utf8')
replacements={
 'ROOT = Path(__file__).resolve().parents[1]':'ROOT = Path('+repr(str(ROOT))+')',
 "OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])":'OUT = Path('+repr(str(OUT))+')',
 "ROOT/'dist/AI-Fill/PSAIFill.exe'":'Path('+repr(str(exe))+')',
 "sources = [ROOT/'tests/ReferenceMentionPopupTests.cs']":"sources = [ROOT/'tests/WebViewPatchTests.cs']",
 '[str(EXE), str(ROOT), str(OUT), str(log)]':'[str(EXE), str(ROOT), "move-mask-production-cases.js", str(OUT/"fixtures.json"), str(log)]',
 '85000':'65000'
}
for a,b in replacements.items():assert a in launcher,a;launcher=launcher.replace(a,b)
p=OUT/'launch.py';p.write_text(launcher,'utf8')
r=subprocess.run([sys.executable,'-X','utf8',str(p)],capture_output=True,timeout=75)
(OUT/'launcher.log').write_bytes(r.stdout+r.stderr)
(OUT/'canvas-inputs.json').write_text(json.dumps({str(p.relative_to(ROOT)):sha(p) for p in [ROOT/'tests/WebViewPatchTests.cs',ROOT/'tests/move-mask-production-cases.js',*[ROOT/'web'/n for n in ['app.js','selection-transition.js','patch-compose.js','patch-match.js','selection-alpha.js','image-geometry.js']]]},indent=2),'utf8')
print(r.stdout.decode('utf8','replace'));print(r.stderr.decode('utf8','replace'));print(OUT)
r.check_returncode()
