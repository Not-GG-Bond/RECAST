"""Opt-in real-image return/preset regression; requires a named open PS image."""
from pathlib import Path
import json
import shutil
import subprocess
import sys
import uuid
import numpy as np
from PIL import Image

root = Path(__file__).resolve().parents[1]
if len(sys.argv) != 2:
    raise SystemExit('Pass the exact name of the open image authorized for testing.')
out = root / 'test-results' / ('current-image-return-' + uuid.uuid4().hex[:8])
out.mkdir()
release = root / 'dist/AI-Fill'
for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
    shutil.copy2(release / name, out / name)
shutil.copytree(release / 'presets', out / 'presets')
exe = out / 'CurrentImageReturnTests.exe'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', str(out / 'PSAIFill.exe')]
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64', '/out:' + str(exe)] + ['/r:' + x for x in refs] + [str(root / 'tests/CurrentImageReturnTests.cs')], check=True)
with (out / 'native.log').open('wb') as log:
    run = subprocess.run([str(exe), str(out), sys.argv[1]], stdout=log, stderr=subprocess.STDOUT, timeout=230)
print('ARTIFACTS:', out, flush=True)
print((out / 'native.log').read_text('utf-8', errors='replace'), flush=True)
run.check_returncode()

def pixels(name):
    with Image.open(out / name) as image:
        return np.asarray(image.convert('RGBA'), dtype=np.int16)

report = {}
for label, a, b in (
    ('raw_return', 'before.png', 'after-raw.png'),
    ('preset_return', 'graded-return.png', 'after-preset.png'),
    ('switch_back', 'before.png', 'after-switch-back.png'),
    ('preset_effect', 'raw-return.png', 'graded-return.png'),
):
    before, after = pixels(a), pixels(b)
    assert before.shape == after.shape, (label, before.shape, after.shape)
    diff = np.abs(after - before)
    report[label] = {
        'size': [before.shape[1], before.shape[0]],
        'rgb_mean_absolute': float(diff[:, :, :3].mean()),
        'rgb_max_absolute': int(diff[:, :, :3].max()),
        'mean_rgb_bias': (after[:, :, :3] - before[:, :, :3]).mean(axis=(0, 1)).tolist(),
        'changed_pixels': int(np.any(diff, axis=2).sum()),
        'alpha_max_difference': int(diff[:, :, 3].max()),
    }
    if label != 'preset_effect':
        assert report[label]['rgb_max_absolute'] <= 1 and report[label]['alpha_max_difference'] == 0, (label, report[label])
    else:
        assert report[label]['rgb_mean_absolute'] > .1 and report[label]['alpha_max_difference'] == 0, report[label]
    print('PASS:', label, json.dumps(report[label]), flush=True)
(out / 'report.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
