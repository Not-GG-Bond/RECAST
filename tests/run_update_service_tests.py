"""Isolated updater-service regression tests. Every HTTP response is local mock data."""
from pathlib import Path
import subprocess
import uuid

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results'/('update-service-'+uuid.uuid4().hex[:8])
OUT.mkdir(parents=True)
EXE=OUT/'UpdateServiceTests.exe'
refs=['System.dll','System.Core.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(EXE)]+['/r:'+value for value in refs]+[str(ROOT/path) for path in ('host/UpdatePackage.cs','host/UpdateService.cs','tests/UpdateServiceTests.cs')],check=True)
print('ARTIFACTS:',OUT,flush=True)
with (OUT/'tests.log').open('w',encoding='utf-8') as log:
    result=subprocess.run([str(EXE),str(OUT/'cases')],stdout=log,stderr=subprocess.STDOUT,timeout=90)
print((OUT/'tests.log').read_text('utf-8'),end='')
result.check_returncode()
