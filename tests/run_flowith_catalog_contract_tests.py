"""Only the installed catalogue parsing/input-contract defect; no UI/network."""
from pathlib import Path
import subprocess
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results/flowith-catalog-contract';OUT.mkdir(parents=True,exist_ok=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Net.Http.dll','System.Web.Extensions.dll']
sources=['host/ApiClient.cs','host/ModelCatalog.cs','host/GenerationPlan.cs','host/FlowithCowork.cs','host/FlowithJobs.cs','tests/FlowithCatalogContractTests.cs']
exe=OUT/'FlowithCatalogContractTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),*['/r:'+x for x in refs],*[str(ROOT/x) for x in sources]],check=True)
run=subprocess.run([str(exe)],capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW)
(OUT/'run.log').write_bytes(run.stdout+run.stderr);print((run.stdout+run.stderr).decode('utf-8',errors='replace'));run.check_returncode()
