"""Isolated credential tests: no real profile, Flowith, UI or system clipboard."""
from pathlib import Path
import subprocess, time
root=Path(__file__).resolve().parents[1]
out=root/'test-results'/('flowith-client-credentials-'+time.strftime('%Y%m%d-%H%M%S'))
out.mkdir(parents=True)
sources=['host/ApiClient.cs','host/ModelCatalog.cs','host/GenerationPlan.cs','host/FlowithCowork.cs','host/FlowithAccountService.cs','host/FlowithServiceCredentials.cs','host/BuildInfo.cs','host/FlowithJobs.cs','tests/FlowithClientCredentialTests.cs']
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll']
exe=out/'CredentialTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),*['/r:'+x for x in refs],*[str(root/x) for x in sources]],check=True)
run=subprocess.run([str(exe),str(out/'fixture')],capture_output=True)
(out/'run.log').write_bytes(run.stdout+run.stderr)
print((run.stdout+run.stderr).decode('utf-8',errors='replace'));print(out)
run.check_returncode()
