"""Real native startup ABI and parent-window readiness; private files and hidden fixture only."""
from pathlib import Path
import ctypes
import json
import os
import shutil
import subprocess
import time
import uuid

root=Path(__file__).resolve().parents[1]
out=root/'test-results'/('autostart-'+uuid.uuid4().hex[:8])
out.mkdir()
runtime=out/'portable folder'
runtime.mkdir()
native=runtime/'AI Fill.8li'
shutil.copy2(root/'dist/AI-Fill/AI Fill.8li',native)
csc='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
zig=next((root/'.deps').glob('zig-*/zig.exe'))
subprocess.run([str(zig),'c++','-target','x86_64-windows-gnu','-O2','-static','-municode',str(root/'tests/NativeStartupDriver.cpp'),'-o',str(out/'NativeStartupDriver.exe'),'-luser32'],check=True)
subprocess.run([csc,'/nologo','/target:winexe','/out:'+str(runtime/'PSAIFill.exe'),'/r:System.Web.Extensions.dll',str(root/'tests/FakeStartupHost.cs')],check=True)
environment=os.environ.copy()
environment['LOCALAPPDATA']=str(out/'private-localappdata')
marker=Path(environment['LOCALAPPDATA'])/'PSAIFill/autostart.disabled'
marker.parent.mkdir(parents=True)
log=out/'launches.jsonl'
environment['PSAIFILL_STARTUP_TEST_LOG']=str(log)

def launches(mode,count):
    log.unlink(missing_ok=True)
    subprocess.run([str(out/'NativeStartupDriver.exe'),str(native),mode],env=environment,check=True,timeout=5)
    until=time.monotonic()+3
    records=[]
    while time.monotonic()<until:
        records=[json.loads(line) for line in log.read_text('utf-8').splitlines()] if log.exists() else []
        if len(records)>=count and (count>0 or time.monotonic()>until-2.7):break
        time.sleep(.05)
    assert len(records)==count,(mode,records)
    return records

assert not launches('load',0)
print('PASS: Loading native DLL alone launches no process and does no startup work in DllMain')
records=launches('startup',1)
assert '--photoshop-startup' in records[0] and '--photoshop-pid' in records[0]
print('PASS: Real Startup ABI launches one automatic host, with parent PID, even if Startup is repeated')
records=launches('both',2)
assert sum('--photoshop-startup' in row for row in records)==1
print('PASS: Manual command remains available after automatic startup')
marker.write_text('disabled')
assert not launches('startup',0)
print('PASS: Native startup respects the user preference without creating a helper process')
records=launches('manual',1)
assert '--photoshop-startup' not in records[0]
print('PASS: Manual command still starts the plugin when automatic startup is disabled')
marker.unlink()
helper=runtime/'PSAIFill.exe'
helper.rename(runtime/'saved-host.exe')
assert not launches('startup',0)
print('PASS: Missing helper during automatic startup returns without any blocking native dialog')

refs=['System.dll','System.Core.dll']
sources=['host/PhotoshopStartup.cs','host/PhotoshopWindow.cs','tests/PhotoshopStartupTests.cs']
subprocess.run([csc,'/nologo','/platform:x64','/out:'+str(out/'Photoshop.exe')]+['/r:'+r for r in refs]+[str(root/p) for p in sources],check=True)
subprocess.run([str(out/'Photoshop.exe'),str(out/'managed-profile')],check=True,timeout=12)
print('Artifacts:',out)
