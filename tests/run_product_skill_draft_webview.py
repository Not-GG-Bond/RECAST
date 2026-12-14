"""Reuse private-desktop WebView runner; no foreground/PS/shared profile."""
from pathlib import Path
import hashlib,json,subprocess,sys,uuid
ROOT=Path(__file__).resolve().parents[1]
logic=Path(sys.argv[1]).resolve();OUT=Path('D:/AI-Fill-build-cache/skill-counts-0183')/('webview-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
source=(ROOT/'tests/run_reference_mentions_tests.py').read_text('utf8')
for before,after in {
 'ROOT = Path(__file__).resolve().parents[1]':'ROOT = Path('+repr(str(ROOT))+')',
 "OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])":'OUT = Path('+repr(str(OUT))+')',
 "ROOT/'dist/AI-Fill/PSAIFill.exe'":'Path('+repr(str(logic/'ProductSkillDraftTests.exe'))+')',
 "sources = [ROOT/'tests/ReferenceMentionPopupTests.cs']":"sources = [ROOT/'tests/ProductSkillDraftWebView.cs']",
 "OUT/'PSAIFill.exe'":"OUT/'ProductSkillDraftTests.exe'",
 '85000':'35000'
}.items():
 assert before in source,before
 source=source.replace(before,after)
launch=OUT/'launch.py';launch.write_text(source,'utf8')
r=subprocess.run([sys.executable,'-X','utf8',str(launch)],capture_output=True,timeout=45)
(OUT/'launcher.log').write_bytes(r.stdout+r.stderr)
files=[ROOT/'tests/ProductSkillDraftWebView.cs',ROOT/'tests/run_product_skill_draft_webview.py',*[ROOT/'web'/n for n in ('app.js','product-skills.js','ui.js')]]
(OUT/'inputs.json').write_text(json.dumps({p.relative_to(ROOT).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in files},indent=2),'utf8')
print(r.stdout.decode('utf8','replace'));print(r.stderr.decode('utf8','replace'));print(OUT);r.check_returncode()
