"""Bounded real normalizer timing; reuse the existing private-desktop Canvas fixture."""
from pathlib import Path
import hashlib,json,shutil,subprocess,sys,uuid,os
ROOT=Path(__file__).resolve().parents[1]
RELEASE=Path('D:/AI-Fill-build-cache/candidate-0191/AI-Fill')
LABEL=sys.argv[1]
CASES=sys.argv[2] if len(sys.argv)>2 else 'compose-responsiveness-cases.js'
if '--package' in sys.argv:
    RELEASE=Path(sys.argv[sys.argv.index('--package')+1]).resolve()
    assert (RELEASE/'PSAIFill.exe').is_file() and (RELEASE/'web/patch-match-worker.js').is_file()
OUT=Path('D:/AI-Fill-build-cache/compose-responsiveness-0192')/(LABEL+'-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
(OUT/'fixtures.json').write_text(json.dumps({'label':LABEL,'sizes':[2048,4096]}),'utf8')
BROWSER_ROOT=ROOT
if '--package' in sys.argv:
    BROWSER_ROOT=OUT/'packaged-page';shutil.copytree(RELEASE/'web',BROWSER_ROOT/'web',copy_function=os.link)
    (BROWSER_ROOT/'tests').mkdir();shutil.copy2(ROOT/'tests'/CASES,BROWSER_ROOT/'tests'/CASES)
if '--baseline' in sys.argv:
    BROWSER_ROOT=OUT/'baseline-page';shutil.copytree(RELEASE/'web',BROWSER_ROOT/'web')
    (BROWSER_ROOT/'tests').mkdir();shutil.copy2(ROOT/'tests'/CASES,BROWSER_ROOT/'tests'/CASES)
launcher=(ROOT/'tests/run_reference_mentions_tests.py').read_text('utf8')
replacements={
 'ROOT = Path(__file__).resolve().parents[1]':'ROOT = Path('+repr(str(ROOT))+')',
 "OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])":'OUT = Path('+repr(str(OUT))+')',
 "ROOT/'dist/AI-Fill/PSAIFill.exe'":'Path('+repr(str(RELEASE/'PSAIFill.exe'))+')',
 "sources = [ROOT/'tests/ReferenceMentionPopupTests.cs']":"sources = [ROOT/'tests/WebViewPatchTests.cs']",
 '[str(EXE), str(ROOT), str(OUT), str(log)]':'[str(EXE), '+repr(str(BROWSER_ROOT))+', '+repr(CASES)+', str(OUT/"fixtures.json"), str(log)]',
}
for a,b in replacements.items():assert a in launcher,a;launcher=launcher.replace(a,b)
(OUT/'launch.py').write_text(launcher,'utf8')
files=[ROOT/'tests'/n for n in ['run_compose_responsiveness.py',CASES,'WebViewPatchTests.cs']]+[BROWSER_ROOT/'web'/n for n in ['app.js','patch-compose.js','patch-match.js','patch-match-worker.js','index.html','user-color-v1.png'] if (BROWSER_ROOT/'web'/n).exists()]
(OUT/'inputs.json').write_text(json.dumps({str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in files},indent=2),'utf8')
print(str(OUT),flush=True)
r=subprocess.run([sys.executable,'-X','utf8',str(OUT/'launch.py')],capture_output=True,timeout=90)
(OUT/'launcher.log').write_bytes(r.stdout+r.stderr)
print(r.stdout.decode('utf8','replace'));print(r.stderr.decode('utf8','replace'))
for p in (BROWSER_ROOT/'test-results/patch-compose').glob('responsiveness-'+LABEL+'*'):shutil.copy2(p,OUT/p.name)
print(str(OUT),flush=True);r.check_returncode()
