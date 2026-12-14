from pathlib import Path
import hashlib,json,shutil,subprocess,sys,uuid
ROOT=Path.cwd()
BASE=ROOT/'test-results/color-correction-0166'
OUT=BASE/('baseline-canvas' if '--baseline' in sys.argv else 'canvas-'+uuid.uuid4().hex[:8])
OUT.mkdir(parents=True,exist_ok=True)
files=['image-geometry.js','selection-alpha.js','patch-match.js','patch-compose.js']
for name in files:
    source=BASE/'baseline/web'/name if '--baseline' in sys.argv and (BASE/'baseline/web'/name).exists() else ROOT/'web'/name
    shutil.copy2(source,OUT/name)
shutil.copy2(ROOT/'tests/color-cast-compose-cases.js',OUT/'review.js')
shutil.copy2(ROOT/'web/user-color-v1.png',OUT/'user-color-v1.png')
(OUT/'review.html').write_text('<!doctype html><meta charset="utf-8">'+''.join('<script src="'+n+'"></script>' for n in files+['review.js']),'utf8')
(OUT/'source-hashes.json').write_text(json.dumps({n:hashlib.sha256((OUT/n).read_bytes()).hexdigest() for n in files+['review.js']},indent=2),'utf8')
launcher=(ROOT/'tests/run_reference_mentions_tests.py').read_text('utf8')
replacements={
 'ROOT = Path(__file__).resolve().parents[1]':'ROOT = Path('+repr(str(ROOT))+')',
 "OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])":'OUT = Path('+repr(str(OUT))+')',
 "ROOT/'dist/AI-Fill/PSAIFill.exe'":"ROOT/'build/candidate-0165/AI-Fill/PSAIFill.exe'",
 "sources = [ROOT/'tests/ReferenceMentionPopupTests.cs']":"sources = [ROOT/'tests/ColorCastComposeTests.cs']",
 '[str(EXE), str(ROOT), str(OUT), str(log)]':'[str(EXE), str(OUT), str(OUT), str(log)]',
 '85000':'55000'
}
for a,b in replacements.items():
    assert a in launcher,a
    launcher=launcher.replace(a,b)
path=OUT/'launch.py';path.write_text(launcher,'utf8')
result=subprocess.run(['python','-X','utf8',str(path)],capture_output=True,timeout=65)
(OUT/'launcher.log').write_bytes(result.stdout+result.stderr)
print(result.stdout.decode('utf8',errors='replace'),end='');print(result.stderr.decode('utf8',errors='replace'),end='')
raise SystemExit(result.returncode)
