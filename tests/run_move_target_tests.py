from pathlib import Path
import subprocess,hashlib,json
root=Path(__file__).resolve().parents[1]
out=Path('D:/AI-Fill-build-cache/move-target-0177');out.mkdir(exist_ok=True,parents=True)
sources=[root/'host/MoveRepairCapture.cs',root/'tests/MoveRepairTargetScriptTests.cs']
exe=out/'MoveRepairTargetScriptTests.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/r:System.Web.Extensions.dll','/out:'+str(exe)]+list(map(str,sources)),capture_output=True)
(out/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
logs=[]
for cmd in [[str(exe),str(out/'validation.js')],['node',str(root/'tests/test_move_target_script.js'),str(out/'validation.js')]]:
 r=subprocess.run(cmd,capture_output=True);logs.append(r.stdout+r.stderr)
 (out/'checks.log').write_bytes(b'\n'.join(logs));print((r.stdout+r.stderr).decode('utf8',errors='replace'));r.check_returncode()
(out/'inputs.json').write_text(json.dumps({str(p.relative_to(root)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources},indent=2),'utf8')
print(out)
