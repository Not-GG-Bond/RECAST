"""Offline Flowith cost, journal, recovery and batch tests. No real CLI/network."""
from pathlib import Path
import subprocess,uuid,json
r=Path(__file__).resolve().parents[1];out=r/'test-results'/('flowith-'+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll']
sources=['host/ApiClient.cs','host/ModelCatalog.cs','host/GenerationPlan.cs','host/FlowithCowork.cs','host/FlowithAccountService.cs','host/FlowithServiceCredentials.cs','host/BuildInfo.cs','host/FlowithJobs.cs','tests/FlowithChannelTests.cs']
exe=out/'FlowithChannelTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),*['/r:'+x for x in refs],*[str(r/x) for x in sources]],check=True)
run=subprocess.run([str(exe),str(out/'profile'),str(r/'vendor/flowith-canvas-cowork/scripts/index.ts')],capture_output=True)
(out/'run.log').write_bytes(run.stdout+run.stderr);print((run.stdout+run.stderr).decode('utf-8',errors='replace'));print(out);run.check_returncode()
