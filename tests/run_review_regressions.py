"""Compile current sources and run isolated regressions. No PS/provider access."""
from pathlib import Path
import shutil
import subprocess
import uuid
import sys

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results' / ('review-regressions-' + uuid.uuid4().hex[:8])
OUT.mkdir(parents=True)
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'Microsoft.CSharp.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll']
for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll'):
    source = ROOT / '.deps/webview2/lib/net462' / name
    refs.append(str(source))
    shutil.copy2(source, OUT / name)
print('ARTIFACTS:', OUT, flush=True)
for name in ('ReviewRegressionTests', 'CreationWorkflowTests', 'CreationRecordsTests', 'CreationRepairTests', 'CreationConcurrentSelectionTests',
             'ChatTransferHistoryTests', 'DesignFlowLifecycleTests',
             'DesignFlowHeadlessTests', 'DesignFlowCandidateTests', 'ChannelFailureRegressionTests', 'PhotoshopTimingTests'):
    if len(sys.argv)>1 and name not in sys.argv[1:]: continue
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
    result = subprocess.run([str(exe), str(profile)], capture_output=True, timeout=90)
    (OUT / (name + '.log')).write_bytes(result.stdout + result.stderr)
    print(name + ': ' + str(result.returncode), flush=True)
    if result.returncode:
        print((result.stdout + result.stderr).decode('utf-8', 'replace'))
        result.check_returncode()
for name in (() if len(sys.argv)>1 else ('controller', 'safety', 'render_lifecycle', 'bootstrap')):
    result = subprocess.run(['node', str(ROOT / 'tests' / ('test_properties_' + name + '.js'))], capture_output=True, timeout=30)
    (OUT / ('properties-' + name + '.log')).write_bytes(result.stdout + result.stderr)
    print('properties-' + name + ': ' + str(result.returncode), flush=True)
    result.check_returncode()
