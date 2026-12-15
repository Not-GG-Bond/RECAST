"""Compile and exercise selection cleanup offline; never run PS/host/UI."""
from pathlib import Path
import hashlib
import json
import subprocess

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results/batch-selection-0151'
OUT.mkdir(parents=True, exist_ok=True)
CSC = Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'Microsoft.CSharp.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll']
refs += [str(ROOT / '.deps/webview2/lib/net462' / name) for name in
         ['Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll']]

def run(command, log):
    p = subprocess.run([str(x) for x in command], cwd=ROOT, capture_output=True, text=True, encoding="mbcs", errors="replace")
    (OUT / log).write_text(p.stdout + p.stderr, encoding='utf-8')
    if p.returncode:
        raise SystemExit(p.stdout + p.stderr)
    return p.stdout

host = OUT / 'PSAIFill.compile-only.exe'
run([CSC, '/nologo', '/target:winexe', '/platform:x64', '/out:' + str(host)] +
    ['/r:' + r for r in refs] + sorted((ROOT / 'host').glob('*.cs')), 'compile.log')
# Compile only: this integration executable WOULD create PS test documents.
integration = OUT / 'BatchLayerIntegrationTests.DO-NOT-RUN.exe'
run([CSC, '/nologo', '/platform:x64', '/out:' + str(integration), '/r:' + str(host),
     ROOT / 'tests/BatchLayerIntegrationTests.cs'], 'integration-compile.log')
output = run(['node', ROOT / 'tests/test_batch_selection_lifecycle.js'], 'batch-selection.log')
assert output.count('PASS: ') == 20
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest()
result = {
    'offlineAssertionsPassed': 20,
    'hostCompiled': True,
    'integrationTestCompiled': True,
    'integrationTestExecuted': False,
    'photoshopCalled': False,
    'installed': False,
    'overallAccepted': False,
    'sourceSha256': sha(ROOT / 'host/BatchLayer.cs'),
    'limitations': ['Real Photoshop channel/history behavior unverified',
                    'Shared PSD creation and cross-document placement still activate documents',
                    'No continuous-editing or visual black-frame acceptance'],
}
(OUT / 'result.json').write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
print(json.dumps(result, ensure_ascii=False, indent=2))
