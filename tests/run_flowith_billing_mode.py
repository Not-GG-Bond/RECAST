"""Production billing helper and capability cache. No PS, GUI or real CLI."""
from pathlib import Path
import subprocess,uuid,sys
sys.stdout.reconfigure(encoding='utf8',errors='replace')
r=Path(__file__).resolve().parents[1]
o=r/'test-results/flowith-billing-0163'/('logic-'+uuid.uuid4().hex[:8]);o.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll']
sources=['host/ApiClient.cs','host/ModelCatalog.cs','host/GenerationPlan.cs','host/FlowithCowork.cs','host/FlowithFreeCapabilities.cs','host/GenerationBatch.cs','host/FlowithAccountService.cs','host/FlowithServiceCredentials.cs','host/FlowithJobs.cs','host/BuildInfo.cs','tests/FlowithBillingModeTests.cs']
exe=o/'FlowithBillingModeTests.exe'
build=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),*['/r:'+x for x in refs],*[str(r/x) for x in sources]],capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW)
(o/'compile.log').write_bytes(build.stdout+build.stderr)
if build.returncode:print((build.stdout+build.stderr).decode('utf8','replace'))
build.check_returncode()
run=subprocess.run([str(exe)],capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW,timeout=30)
(o/'run.log').write_bytes(run.stdout+run.stderr)
print((run.stdout+run.stderr).decode('utf8','replace'));print(o)
run.check_returncode()
