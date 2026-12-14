"""Real chat/configuration bridge; replace only the PS/network generation boundary."""
from pathlib import Path
import json,hashlib,shutil,subprocess,uuid
ROOT=Path(__file__).resolve().parents[1];OUT=ROOT/'test-results/creation-settings-0170'/('logic-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
original=ROOT/'host/CreationGeneration.cs'
(OUT/'production-generation-hash.json').write_text(json.dumps({'path':str(original),'sha256':hashlib.sha256(original.read_bytes()).hexdigest(),'boundary':'RunGeneration is substituted; no PS or provider executes.'},indent=2),'utf8')
boundary=OUT/'GenerationBoundary.cs'
boundary.write_text('''using System;using System.Collections.Generic;using System.Threading;using System.Threading.Tasks;namespace PSAICanvas {public sealed partial class FillBar {internal static object[] FixtureGeneration;async Task<object> RunGeneration(Dictionary<string,object> data,Dictionary<string,object> frozenCapture=null,string creationId="",MoveRepairWork moveWork=null,Dictionary<string,object> frozenSettings=null,string frozenApiKey=null,CancellationToken parentToken=default(CancellationToken),Action creationSubmissionStarting=null){FixtureGeneration=new object[]{frozenSettings,frozenApiKey,data};return await Task.FromResult((object)true);}}}''','utf8')
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:
 p=ROOT/'.deps/webview2/lib/net462'/n;refs.append(str(p));shutil.copy2(p,OUT/n)
exe=OUT/'CreationSettingsLeaseTests.exe'
command=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:CreationSettingsLeaseTests','/out:'+str(exe),*['/r:'+r for r in refs],*[str(p) for p in (ROOT/'host').glob('*.cs') if p!=original],str(boundary),str(ROOT/'tests/CreationSettingsLeaseTests.cs')]
r=subprocess.run(command,capture_output=True);(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe),str(OUT/'profile')],capture_output=True,timeout=35);(OUT/'checks.log').write_bytes(r.stdout+r.stderr)
print('ARTIFACTS:',OUT);print((r.stdout+r.stderr).decode('utf-8-sig','replace'));r.check_returncode()
