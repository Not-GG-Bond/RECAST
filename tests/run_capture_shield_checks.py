"""Offline only. Compile FillCapture with fake exports; never launch PS/host/UI."""
from pathlib import Path
import subprocess
import json

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results/night-20261210/capture-shield'
OUT.mkdir(parents=True, exist_ok=True)
CSC = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
exe = OUT / 'CaptureShieldBoundaryTests.exe'

def run(args, name):
    result = subprocess.run(list(map(str, args)), cwd=ROOT, capture_output=True)
    (OUT / (name + '.log')).write_bytes(result.stdout + result.stderr)
    if result.returncode:
        print((result.stdout + result.stderr).decode('utf-8', errors='replace'))
        result.check_returncode()
    return result.stdout.decode('utf-8', errors='replace')

run([CSC, '/nologo', '/target:exe', '/platform:x64', '/out:' + str(exe),
     '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll',
     ROOT / 'host/FillCapture.cs', ROOT / 'host/SelectionRelease.cs',
     ROOT / 'tests/CaptureShieldBoundaryTests.cs'], 'compile')
output = run([exe, OUT / 'exports'], 'boundaries')
result = {'passed': output.count('PASS:'), 'realPhotoshop': False, 'installed': False,
          'scope': 'production FillCapture with fake Photoshop exports; lease lifetime and failure cleanup only'}
(OUT / 'result.json').write_text(json.dumps(result, indent=2), encoding='utf-8')
print(output + json.dumps(result, indent=2))
