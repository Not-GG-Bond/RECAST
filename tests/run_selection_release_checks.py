"""Offline checks only: never starts the host, Photoshop, a browser or an API job."""
from pathlib import Path
import subprocess
import json
import argparse

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--out', type=Path, default=ROOT / 'test-results' / 'selection-release-20261204')
OUT = parser.parse_args().out.resolve()
OUT.mkdir(parents=True, exist_ok=True)
CSC = Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'Microsoft.CSharp.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll']
refs += [str(ROOT / '.deps/webview2/lib/net462' / name) for name in
         ['Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll']]

def run(args):
    result = subprocess.run([str(a) for a in args], cwd=ROOT, capture_output=True, text=True)
    with (OUT / 'checks.log').open('a', encoding='utf-8') as log:
        log.write(result.stdout + result.stderr)
    if result.returncode:
        raise SystemExit(result.stdout + result.stderr)
    return result.stdout

(OUT / 'checks.log').write_text('', encoding='utf-8')
assembly = OUT / 'PSAIFill.exe'
run([CSC, '/nologo', '/target:winexe', '/platform:x64', '/out:' + str(assembly)] +
    ['/r:' + ref for ref in refs] + sorted((ROOT / 'host').glob('*.cs')))
exe = OUT / 'SelectionReleaseTests.exe'
run([CSC, '/nologo', '/platform:x64', '/out:' + str(exe), '/r:' + str(assembly),
     ROOT / 'tests/SelectionReleaseTests.cs'])
output = run([exe])
waiter = OUT / 'CaptureWaiterTests.exe'
# This existing test checks an internal Photoshop helper, so compile it in the
# same assembly rather than changing production visibility for a test runner.
run([CSC, '/nologo', '/target:exe', '/platform:x64', '/main:CaptureWaiterTests', '/out:' + str(waiter)] +
    ['/r:' + ref for ref in refs] + sorted((ROOT / 'host').glob('*.cs')) + [ROOT / 'tests/CaptureWaiterTests.cs'])
waiter_output = run([waiter])
(OUT / 'capture-waiter.log').write_text(waiter_output, encoding='utf-8')

# Check production orchestration as well as the isolated state machine: all
# channel branches (including stainless workflow) must capture/release first.
generation = (ROOT / 'host/CreationGeneration.cs').read_text('utf-8-sig')
release = generation.index('await FillCapture.CompleteSelectionRelease')
assert generation.index('frozenCapture??await CaptureWaiter.Capture') < release
for channel in ('DesignFlow.ReadState(', 'DesignFlow.ResolveTaskCanvas(', 'FlowithCowork.ReadState('):
    assert release < generation.index(channel), channel
assert generation.count('CaptureWaiter.Capture(') == 1
capture = (ROOT / 'host/FillCapture.cs').read_text('utf-8-sig')
part = capture[capture.index('string pixels=ApiClient.DataUrl(File.ReadAllBytes(image));'):]
assert part.index('string fullPreview=') < part.index('SelectionRelease.TryOnce(')
assert 'CREATIONKIND===\'selection\'' in capture and 'meta.Remove("captureHistoryId")' not in capture
guard = capture[capture.index('static string ReleaseCapturedSelection'):capture.index('public static System.Threading.Tasks.Task<string> CompleteSelectionRelease')]
assert guard.index('GetAsyncKeyState') < guard.index('Run(')
assert 'RunSnapshot(' not in guard
assert guard.index('changed-document') < guard.index('changed-history') < guard.index('selection.deselect()')
assert 'app.activeDocument=' not in guard
canvas = capture[capture.index('static Dictionary<string,object> CaptureCanvas'):capture.index('static string ReleaseCapturedSelection')]
assert canvas.count('RunSnapshot(script)') == 1
assert 'PhotoshopRedrawScope.Begin(' not in canvas
validate = capture[capture.index('public static void ValidateCreationVersion'):capture.index('public static void PresentCreationVersion')]
assert 'RunSnapshot(' not in validate and 'Run(' in validate
summary = {'hostCompiled': True, 'logicChecksPassed': output.count('PASS:'),
           'captureWaiterChecksPassed': waiter_output.count('PASS:'),
           'captureBeforeAllChannels': True, 'previewReadBeforeRelease': True,
           'creationSelectionProofRetained': True, 'guardDoesNotActivateDocument': True,
           'realPhotoshopVerified': False, 'installed': False}
(OUT / 'result.json').write_text(json.dumps(summary, indent=2), encoding='utf-8')
print(json.dumps(summary, indent=2))
