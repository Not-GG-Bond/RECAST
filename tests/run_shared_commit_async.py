"""Real file locks + production BatchLayer, fake PS boundary; no GUI/COM."""
from pathlib import Path
import subprocess,uuid,sys
sys.stdout.reconfigure(encoding='utf8',errors='replace')
r=Path(__file__).resolve().parents[1]
o=r/'test-results/shared-commit-0164'/('logic-'+uuid.uuid4().hex[:8]);o.mkdir(parents=True)
api=(r/'host/ApiClient.cs').read_text('utf-8-sig')
# Compile the unchanged production Json helper, without an API client/network.
(o/'Json.cs').write_text(api[:api.index('public sealed partial class ApiClient')]+'\n}\n','utf8')
# Keep production response validation and result metadata while mocking only COM.
ps=(r/'host/Photoshop.cs').read_text('utf-8-sig')
host=(r/'host/Program.cs').read_text('utf-8-sig')
(o/'Placement.cs').write_text('using System; using System.Collections.Generic; namespace PSAICanvas {\n'+
    host[host.index('public sealed class FillResult {'):host.index('sealed class ProcessedImages {')]+
    ps[ps.index('internal sealed class PhotoshopOutcomeUnknownException'):ps.index('    [StructLayout(')]+'} }\n','utf8')
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Net.Http.dll']
csc='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
for name in ['SharedCommitAsyncTests','BatchCommitTests']:
    exe=o/(name+'.exe')
    # The second fixture reuses the boundary types, but has its own entrypoint.
    sources=[r/'host/BatchLayer.cs',r/'host/SharedPsdBuilder.cs',r/'host/VariantPreview.cs',o/'Json.cs',o/'Placement.cs',r/'tests/SharedCommitAsyncTests.cs']
    if name=='BatchCommitTests':sources.append(r/'tests/BatchCommitTests.cs')
    c=subprocess.run([csc,'/nologo','/platform:x64','/main:'+name,'/out:'+str(exe),*['/r:'+x for x in refs],*map(str,sources)],capture_output=True)
    (o/(name+'-compile.log')).write_bytes(c.stdout+c.stderr)
    if c.returncode:print((c.stdout+c.stderr).decode('utf8','replace'));c.check_returncode()
    p=subprocess.run([str(exe),str(o/'files')],capture_output=True,timeout=20)
    (o/(name+'.log')).write_bytes(p.stdout+p.stderr)
    print((p.stdout+p.stderr).decode('utf8','replace'),end='');p.check_returncode()
print('ARTIFACTS:',o)
