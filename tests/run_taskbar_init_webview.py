"""Packaged taskbar receivers with delayed native reply on an unswitched test desktop."""
from pathlib import Path
import hashlib,json,shutil,subprocess,sys,uuid
sys.stdout.reconfigure(encoding='utf-8',errors='replace')
ROOT=Path(__file__).resolve().parents[1]
OUT=Path('D:/AI-Fill-build-cache/taskbar-init-0184')/('baseline-webview-' if '--baseline' in sys.argv else 'fixed-webview-')/uuid.uuid4().hex[:8]
OUT.mkdir(parents=True)
base=Path('D:/AI-Fill-build-cache/candidate-0183/AI-Fill')
shutil.copytree(base/'web',OUT/'page/web')
if '--baseline' not in sys.argv:
 for n in ['ui.js','product-skills.js','app.js']:shutil.copy2(ROOT/'web'/n,OUT/'page/web'/n)
source=(ROOT/'tests/run_reference_mentions_tests.py').read_text('utf8')
for before,after in {
 'ROOT = Path(__file__).resolve().parents[1]':'ROOT = Path('+repr(str(ROOT))+')',
 "OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])":'OUT = Path('+repr(str(OUT))+')',
 "ROOT/'dist/AI-Fill/PSAIFill.exe'":'Path('+repr(str(base/'PSAIFill.exe'))+')',
 "sources = [ROOT/'tests/ReferenceMentionPopupTests.cs']":"sources = [ROOT/'tests/TaskbarInitWebView.cs']",
 '[str(EXE), str(ROOT), str(OUT), str(log)]':'[str(EXE), '+repr(str(OUT/'page'))+', str(OUT), str(log)]',
 '85000':'35000'
}.items():
 assert before in source,before
 source=source.replace(before,after)
launch=OUT/'launch.py';launch.write_text(source,'utf8')
r=subprocess.run([sys.executable,'-X','utf8',str(launch)],capture_output=True,timeout=45)
(OUT/'launcher.log').write_bytes(r.stdout+r.stderr)
(OUT/'inputs.json').write_text(json.dumps({str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in [base/'PSAIFill.exe',OUT/'page/web/ui.js',OUT/'page/web/app.js',OUT/'page/web/product-skills.js',OUT/'page/web/taskbar-layout.js',ROOT/'tests/TaskbarInitWebView.cs']},indent=2),'utf8')
print(r.stdout.decode('utf8','replace'));print(r.stderr.decode('utf8','replace'));print(OUT);r.check_returncode()
