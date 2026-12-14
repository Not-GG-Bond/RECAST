"""Two real-Canvas counterexamples; do not rerun the previous 55-case suite."""
from pathlib import Path
import hashlib,json,shutil,subprocess,sys,uuid
sys.stdout.reconfigure(encoding='utf-8')
ROOT=Path(__file__).resolve().parents[1]
BASE=Path('D:/AI-Fill-build-cache/color-intent-0178')
logic=Path(sys.argv[1]).resolve();OUT=BASE/('canvas-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
old=Path('D:/AI-Fill-build-cache/candidate-0177/AI-Fill/PSAIFill.exe')
freeze=json.loads((ROOT/'build/candidate-0177/freeze.json').read_text('utf8'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
assert sha(old)==freeze['hostOutputSha256']
tested=json.loads((logic/'inputs.json').read_text('utf8'))
assert tested[str(ROOT/'host/GenerationPlan.cs')]==sha(ROOT/'host/GenerationPlan.cs')
exe=logic/'NamedColorComposePlans.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),'/r:'+str(logic/'NamedColorIntentTests.exe'),str(ROOT/'tests/NamedColorComposePlans.cs')],capture_output=True)
(OUT/'plans-compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
subprocess.run([str(exe),str(old),str(OUT/'plans.json')],check=True)
files=['image-geometry.js','selection-alpha.js','patch-match.js','patch-compose.js']
for n in files:shutil.copy2(ROOT/'web'/n,OUT/n)
shutil.copy2(ROOT/'tests/named-color-compose-cases.js',OUT/'review.js')
(OUT/'review.html').write_text('<!doctype html><meta charset="utf-8">'+''.join('<script src="'+n+'"></script>' for n in files+['review.js']),'utf8')
(OUT/'source-hashes.json').write_text(json.dumps({n:sha(OUT/n) for n in files+['review.js','plans.json']}|{'baselineHost':sha(old),'fixedHostCompilation':sha(logic/'NamedColorIntentTests.exe')},indent=2),'utf8')
launcher=(ROOT/'tests/run_reference_mentions_tests.py').read_text('utf8')
replacements={
 'ROOT = Path(__file__).resolve().parents[1]':'ROOT = Path('+repr(str(ROOT))+')',
 "OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])":'OUT = Path('+repr(str(OUT))+')',
 "ROOT/'dist/AI-Fill/PSAIFill.exe'":'Path('+repr(str(old))+')',
 "sources = [ROOT/'tests/ReferenceMentionPopupTests.cs']":"sources = [ROOT/'tests/ColorCastComposeTests.cs']",
 '[str(EXE), str(ROOT), str(OUT), str(log)]':'[str(EXE), str(OUT), str(OUT), str(log)]',
 '85000':'30000'
}
for a,b in replacements.items():assert a in launcher,a;launcher=launcher.replace(a,b)
p=OUT/'launch.py';p.write_text(launcher,'utf8')
r=subprocess.run([sys.executable,'-X','utf8',str(p)],capture_output=True,timeout=40)
(OUT/'launcher.log').write_bytes(r.stdout+r.stderr)
print(r.stdout.decode('utf8',errors='replace'));print(r.stderr.decode('utf8',errors='replace'));print(OUT)
raise SystemExit(r.returncode)
