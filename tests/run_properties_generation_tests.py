"""Compile current host privately; never launch it, Photoshop or generation."""
from pathlib import Path
import subprocess, shutil, zipfile
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results/properties-during-generation-20261210'
OUT.mkdir(exist_ok=True)
CSC='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
def run(args,name):
    r=subprocess.run(list(map(str,args)),capture_output=True)
    (OUT/(name+'.log')).write_bytes(r.stdout+r.stderr)
    if r.returncode: print((r.stdout+r.stderr).decode('utf-8',errors='replace'));r.check_returncode()
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(ROOT/'.deps/webview2/lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
run([CSC,'/nologo','/target:winexe','/platform:x64','/out:'+str(OUT/'PSAIFill.exe'),*['/r:'+r for r in refs],*sorted((ROOT/'host').glob('*.cs'))],'compile')
for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(ROOT/'.deps/webview2/lib/net462'/name,OUT/name)
shutil.copy2(ROOT/'.deps/webview2/build/native/x64/WebView2Loader.dll',OUT/'WebView2Loader.dll')
shutil.copytree(ROOT/'presets',OUT/'presets',dirs_exist_ok=True)
for name in ('PropertiesGenerationTests','PropertiesBatchSafetyTests','PropertiesBridgeTests'):
    run([CSC,'/nologo','/platform:x64','/out:'+str(OUT/(name+'.exe')),*['/r:'+r for r in refs],'/r:'+str(OUT/'PSAIFill.exe'),ROOT/'tests'/(name+'.cs')],name+'-compile')
    run([OUT/(name+'.exe'),OUT/(name+'-profile')],name)
for name in ('controller','safety','bootstrap','render_lifecycle'):
    run(['node',ROOT/'tests'/('test_properties_'+name+'.js')],name)
archive=ROOT/'build/review-20261210-r2/AI-Fill/AI-Fill-Properties.ccx'
old=OUT/'cached149';old.mkdir(exist_ok=True)
with zipfile.ZipFile(archive) as z:
    for n in ('controller.js','panel.js'): (old/n).write_bytes(z.read(n))
run(['node',ROOT/'tests/test_properties_cached_runtime.js',old],'cached-runtime')
print('PASS: source compile and targeted saved-result/dispatcher/panel/cache checks; no PS/network/generation/install')
