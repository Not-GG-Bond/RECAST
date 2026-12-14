"""Isolated DES recovery regressions. All remote calls are mocked; no PS or generation."""
from pathlib import Path
import subprocess
import uuid

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results' / ('designflow-lifecycle-' + uuid.uuid4().hex[:8])
OUT.mkdir(parents=True)
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'Microsoft.CSharp.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll']
refs += [str(ROOT / '.deps/webview2/lib/net462' / name) for name in
         ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll')]
print('ARTIFACTS:', OUT, flush=True)
for name in ('DesignFlowLifecycleTests', 'DesignFlowHeadlessTests', 'DesignFlowCandidateTests'):
    exe = OUT / (name + '.exe')
    compile_result = subprocess.run([
        'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64',
        '/main:' + name, '/out:' + str(exe), *['/r:' + r for r in refs],
        *map(str, (ROOT / 'host').glob('*.cs')), str(ROOT / 'tests' / (name + '.cs'))
    ], capture_output=True)
    (OUT / (name + '-compile.log')).write_bytes(compile_result.stdout + compile_result.stderr)
    if compile_result.returncode:
        print((compile_result.stdout + compile_result.stderr).decode('utf-8', 'replace'))
        compile_result.check_returncode()
    profile = OUT / name
    profile.mkdir()
    result = subprocess.run([str(exe), str(profile)], capture_output=True, timeout=60)
    (OUT / (name + '.log')).write_bytes(result.stdout + result.stderr)
    print((result.stdout + result.stderr).decode('utf-8', 'replace'), flush=True)
    result.check_returncode()
