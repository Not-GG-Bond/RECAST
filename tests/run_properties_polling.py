"""Only local policy and shared-renderer regressions; no Photoshop/network."""
from pathlib import Path
import subprocess,json
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results/properties-polling-0175'
OUT.mkdir(exist_ok=True)
checks={}
def run(name,command):
    r=subprocess.run(list(map(str,command)),capture_output=True,timeout=45)
    (OUT/(name+'.log')).write_bytes(r.stdout+r.stderr)
    print(r.stdout.decode('utf8',errors='replace'));r.check_returncode()
    checks[name]={'log':(OUT/(name+'.log')).relative_to(ROOT).as_posix(),'checks':sum(x.startswith('PASS: ') for x in r.stdout.decode('utf8',errors='replace').splitlines())}
csc='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
exe=OUT/'PropertiesReadPolicyTests.exe'
r=subprocess.run([csc,'/nologo','/out:'+str(exe),str(ROOT/'host/PropertiesReadPolicy.cs'),str(ROOT/'tests/PropertiesReadPolicyTests.cs')],capture_output=True)
(OUT/'compile-policy.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
run('policy',[exe])
for name in ['native_properties_polling','properties_controller','properties_bootstrap','properties_render_lifecycle','properties_safety']:
    run(name,['node',ROOT/'tests'/('test_'+name+'.js')])
(OUT/'check-index.json').write_text(json.dumps(checks,indent=2),'utf8')
