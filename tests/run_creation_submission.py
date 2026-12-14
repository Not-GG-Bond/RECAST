"""No UI/PS/provider. Real host/window; second build substitutes only RunGeneration."""
from pathlib import Path
import hashlib,json,shutil,subprocess,uuid
ROOT=Path(__file__).resolve().parents[1]
OUT=Path('D:/AI-Fill-build-cache/creation-submit-boundary-0187')/('logic-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
for name in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:
    source=ROOT/'.deps/webview2/lib/net462'/name;refs.append(str(source));shutil.copy2(source,OUT/name)
sources=sorted((ROOT/'host').glob('*.cs'))+[ROOT/'tests/CreationSubmissionTests.cs']
(OUT/'inputs.json').write_text(json.dumps({str(p.relative_to(ROOT)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources},indent=2),'utf8')
for mode in ['full','provider-boundary']:
    exe=OUT/(mode+'.exe');args=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:CreationSubmissionTests','/out:'+str(exe)]
    if mode!='full':args+=['/define:BOUNDARY_STUB']
    args+=['/r:'+r for r in refs]+[str(p) for p in sources if mode=='full' or p.name!='CreationGeneration.cs']
    run=subprocess.run(args,capture_output=True);(OUT/(mode+'-compile.log')).write_bytes(run.stdout+run.stderr);run.check_returncode()
    try:run=subprocess.run([str(exe),str(OUT/(mode+'-profile'))],capture_output=True,timeout=40)
    except subprocess.TimeoutExpired as e:
        (OUT/(mode+'-checks-timeout.log')).write_bytes((e.stdout or b'')+(e.stderr or b''));raise
    (OUT/(mode+'-checks.log')).write_bytes(run.stdout+run.stderr)
    print((run.stdout+run.stderr).decode('utf8','replace'));print('ARTIFACTS:',OUT);run.check_returncode()
