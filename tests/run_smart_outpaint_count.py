"""Count-only review: production JS packets -> host count/prompt/scheduler helpers.

No native window, COM, Photoshop, model request, clipboard or installation.
"""
from pathlib import Path
import hashlib,json,subprocess,sys

sys.stdout.reconfigure(encoding='utf8')

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'build/review-smart-outpaint-count-20261211/checks'
OUT.mkdir(parents=True,exist_ok=False)
CSC=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')

def run(label,command):
    result=subprocess.run(command,cwd=ROOT,capture_output=True,timeout=60)
    (OUT/(label+'.log')).write_bytes(result.stdout+result.stderr)
    result.check_returncode()
    lines=(result.stdout+result.stderr).decode('utf8',errors='replace').splitlines()
    count=sum(line.startswith('PASS:') for line in lines)
    print(label+': '+str(count)+' assertions; '+(lines[-1] if lines else 'compiled'))
    return count

packets=OUT/'packets.json'
renderer=run('renderer',['node',str(ROOT/'tests/test_smart_outpaint_count.js'),str(ROOT),str(packets)])
references=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll',
    'System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
references += [str(ROOT/'.deps/webview2/lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
results={'renderer':renderer}
for main in ('SmartOutpaintCountTests','ExpansionBatchCountTests'):
    exe=OUT/(main+'.exe')
    command=[str(CSC),'/nologo','/platform:x64','/main:'+main,'/out:'+str(exe)]
    run(main+'-compile',command+['/reference:'+r for r in references]+[str(p) for p in (ROOT/'host').glob('*.cs')]+[str(ROOT/'tests'/(main+'.cs'))])
    results[main]=run(main,[str(exe)]+([str(packets)] if main=='SmartOutpaintCountTests' else []))

def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
baseline=ROOT/'build/review-smart-outpaint-count-20261211'
before=json.loads((baseline/'pre-change-source.json').read_text('utf8'))
unchanged={n:sha(ROOT/n)==h for n,h in before.items()}
assert all(unchanged.values()),unchanged
installed=Path('C:/RuanJian/PS2026/Adobe Photoshop 2026/Plug-ins/AI-Fill')
assets=['web/app.js','web/taskbar-layout.js','web/taskbar-resting.js']
same={n:sha(ROOT/n)==sha(installed/n) for n in assets}
assert all(same.values()),same
freeze=json.loads((ROOT/'build/candidate-0158/freeze.json').read_text('utf8'))
host_unchanged={n:sha(ROOT/n)==h for n,h in freeze['sourceHashes'].items() if n.startswith('host/')}
assert all(host_unchanged.values()),[n for n,v in host_unchanged.items() if not v]
assert sha(installed/'PSAIFill.exe')==freeze['fileHashes']['AI-Fill/PSAIFill.exe']
report={'checks':results,'productionFilesChanged':[], 'preChangeFilesUnchanged':unchanged,
    'installedAssetsEqualTestedSource':same,'allFrozenHostSourcesUnchanged':True,
    'installedExecutableEqualFrozen158':True,'installedVersion':'0.3.158',
    'realPSAcceptance':False,'networkRequests':0,'installationPerformed':False,
    'boundary':'Actual button handlers and host count/prompt/scheduler helpers tested; full RunGeneration/PS/channel-server pipeline not executed.'}
(OUT/'checks.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),'utf8')
print('Production source and installed 158 unchanged; no build, installation, PS interaction or model request.')
