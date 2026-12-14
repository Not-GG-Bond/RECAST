"""Compile the independent helper and run real-filesystem/mocked-process fixtures.

Never starts Photoshop, the installed plugin, a browser, or a generation API.
Artifacts and fixture backups are retained under test-results for review.
"""
from pathlib import Path
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('update-transactions-' + uuid.uuid4().hex[:8])
out.mkdir(parents=True)
csc = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
refs = ['System.dll', 'System.Core.dll', 'System.Web.Extensions.dll',
        'System.Security.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll']
sources = [str(root / 'host/UpdatePackage.cs'), str(root / 'updates/Updater.cs')]
helper = out / 'PSAIFillUpdater.exe'
subprocess.run([csc, '/nologo', '/target:winexe', '/platform:x64', '/out:' + str(helper)]
               + ['/r:' + ref for ref in refs] + sources, check=True)
exe = out / 'UpdateTransactionTests.exe'
subprocess.run([csc, '/nologo', '/platform:x64', '/main:UpdateTransactionTests', '/out:' + str(exe)]
               + ['/r:' + ref for ref in refs] + sources + [str(root / 'tests/UpdateTransactionTests.cs')], check=True)
result = subprocess.run([str(exe), str(out / 'fixtures')], capture_output=True, timeout=120)
log = result.stdout + result.stderr
(out / 'tests.log').write_bytes(log)
print(log.decode('utf-8', errors='replace').replace('\r\n', '\n'), end='')
result.check_returncode()
