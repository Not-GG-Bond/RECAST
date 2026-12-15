"""Count-only review: production JS packets -> host count/prompt/scheduler helpers.

No native window, COM, Photoshop, model request, clipboard or installation.
"""
from pathlib import Path
import subprocess, sys, tempfile

ROOT=Path(__file__).resolve().parents[1]
build=Path(sys.argv[1]).resolve()
assert (build/'RECAST.exe').is_file()
CSC=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')

def run(label, command):
    result=subprocess.run(command,cwd=ROOT,capture_output=True,timeout=90)
    output=(result.stdout+result.stderr).decode('utf8',errors='replace')
    if result.returncode:
        print(output)
        result.check_returncode()
    print(label, sum(line.startswith('PASS:') for line in output.splitlines()), 'checks', output.splitlines()[-1:] )

with tempfile.TemporaryDirectory(prefix='recast-outpaint-') as temp:
    out=Path(temp)
    packets=out/'packets.json'
    run('renderer',['node',str(ROOT/'tests/test_smart_outpaint_count.js'),str(build),str(packets)])
    references=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll',
        'System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
    references += [str(build/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
    for main in ('SmartOutpaintCountTests','ExpansionBatchCountTests'):
        exe=out/(main+'.exe')
        command=[str(CSC),'/nologo','/platform:x64','/main:'+main,'/out:'+str(exe)]
        run(main+'-compile',command+['/reference:'+r for r in references]+[str(p) for p in (ROOT/'host').glob('*.cs')]+[str(ROOT/'tests'/(main+'.cs'))])
        run(main,[str(exe)]+([str(packets)] if main=='SmartOutpaintCountTests' else []))
