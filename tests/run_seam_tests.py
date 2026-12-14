"""Compile and run isolated real-Photoshop seam placement checks.

--build-only compiles without starting Photoshop or contacting its automation API.
Generate fixtures first with WebViewPatchTests.exe (no provider API is used).
"""
from pathlib import Path
import argparse
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--build-only', action='store_true')
parser.add_argument('--hard-batch-only', action='store_true',
                    help='Run only the isolated 300 dpi hard-edge batch case')
parser.add_argument('--outpaint-only', action='store_true',
                    help='Run only automatic expansion cases')
args = parser.parse_args()
release = ROOT / 'dist/AI-Fill'
out = ROOT / 'test-results/seam-placement-runner'
out.mkdir(parents=True, exist_ok=True)
for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll',
             'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
    shutil.copy2(release / name, out / name)
compiler = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
exe = out / 'SeamPlacementTests.exe'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll',
        'System.Windows.Forms.dll', str(out / 'PSAIFill.exe')]
subprocess.run([compiler, '/nologo', '/platform:x64', '/out:' + str(exe)] +
               ['/r:' + ref for ref in refs] +
               [str(ROOT / 'tests/SeamPlacementTests.cs')], check=True)
print('PASS: SeamPlacementTests compiled; no Photoshop calls made during build')
if not args.build_only:
    command = [str(exe), str(ROOT / 'test-results/patch-compose'),
               str(ROOT / 'test-results/seam-placement')]
    if args.hard_batch_only:
        command.append('--hard-batch-only')
    if args.outpaint_only:
        command.append('--outpaint-only')
    try:
        subprocess.run(command, check=True, timeout=180)
    except subprocess.TimeoutExpired:
        print('TIMEOUT: test helper stopped. Cleanup metadata: ' +
              str(ROOT / 'test-results/seam-placement/cleanup-state.json'),
              flush=True)
        raise
