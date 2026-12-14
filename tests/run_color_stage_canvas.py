"""Production app.js bridge/compose real Canvas; no PS or desktop input."""
from pathlib import Path
import hashlib,json,shutil,subprocess,sys,uuid
sys.stdout.reconfigure(encoding='utf-8')
ROOT=Path(__file__).resolve().parents[1]
logic=Path(sys.argv[1]).resolve();OUT=Path('D:/AI-Fill-build-cache/color-stages-0182')/('canvas-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
tested=json.loads((logic/'inputs.json').read_text('utf8'));assert all(sha(ROOT/n)==h for n,h in tested.items())
(OUT/'fixtures.json').write_text('[]','utf8')
launcher=(ROOT/'tests/run_reference_mentions_tests.py').read_text('utf8')
replacements={
 'ROOT = Path(__file__).resolve().parents[1]':'ROOT = Path('+repr(str(ROOT))+')',
 "OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])":'OUT = Path('+repr(str(OUT))+')',
 "ROOT/'dist/AI-Fill/PSAIFill.exe'":'Path('+repr(str(logic/'ColorStageEvidenceTests.exe'))+')',
 "sources = [ROOT/'tests/ReferenceMentionPopupTests.cs']":"sources = [ROOT/'tests/WebViewPatchTests.cs']",
 '[str(EXE), str(ROOT), str(OUT), str(log)]':'[str(EXE), str(ROOT), "color-stage-production-cases.js", str(OUT/"fixtures.json"), str(log)]',
 '85000':'65000'
}
for a,b in replacements.items():assert a in launcher,a;launcher=launcher.replace(a,b)
# CLR references bind by assembly identity, not an arbitrarily renamed file.
launcher=launcher.replace("OUT/'PSAIFill.exe'", "OUT/'ColorStageEvidenceTests.exe'")
p=OUT/'launch.py';p.write_text(launcher,'utf8')
r=subprocess.run([sys.executable,'-X','utf8',str(p)],capture_output=True,timeout=75)
(OUT/'launcher.log').write_bytes(r.stdout+r.stderr)
files=[ROOT/'tests/WebViewPatchTests.cs',ROOT/'tests/color-stage-production-cases.js',*[ROOT/'web'/n for n in ['app.js','patch-compose.js','patch-match.js','selection-alpha.js','selection-transition.js','image-geometry.js','user-color-v1.png']]]
(OUT/'inputs.json').write_text(json.dumps({str(p.relative_to(ROOT)):sha(p) for p in files},indent=2),'utf8')
for p in (ROOT/'test-results/patch-compose').glob('0182-color-stages-*'):shutil.copy2(p,OUT/p.name)
print(r.stdout.decode('utf8','replace'));print(r.stderr.decode('utf8','replace'));print(OUT,flush=True);r.check_returncode()
helper=ROOT/'tests/ColorStageProtocolEvidence.cs'
refs=['System.dll','System.Core.dll',str(logic/'ColorStageEvidenceTests.exe')]
exe=OUT/'ColorStageProtocolEvidence.exe'
c=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+n for n in refs]+[str(helper)],capture_output=True)
(OUT/'protocol-compile.log').write_bytes(c.stdout+c.stderr);c.check_returncode()
# Assembly identity must also be available beside this narrow persistence check.
shutil.copy2(logic/'ColorStageEvidenceTests.exe',OUT/'ColorStageEvidenceTests.exe')
p=subprocess.run([str(exe),str(OUT)],capture_output=True,timeout=10)
(OUT/'protocol.log').write_bytes(p.stdout+p.stderr);print(p.stdout.decode('utf8','replace'));p.check_returncode()
(OUT/'inputs.json').write_text(json.dumps({str(p.relative_to(ROOT)):sha(p) for p in files+[helper,ROOT/'tests/run_color_stage_canvas.py']},indent=2),'utf8')
