from pathlib import Path
import argparse, subprocess, tempfile, shutil

root = Path(__file__).resolve().parents[1]
args = argparse.ArgumentParser()
args.add_argument('--deps', type=Path, required=True)
args.add_argument('--scratch', type=Path, required=True)
opt = args.parse_args()
refs = ['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',
        'System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll',
        'System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
with tempfile.TemporaryDirectory(dir=opt.scratch) as folder:
    exe = Path(folder)/'checks.exe'
    for name in ('Core','WinForms'):
        refs.append(shutil.copy(opt.deps/'webview2/lib/net462'/('Microsoft.Web.WebView2.'+name+'.dll'), folder))
    subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64',
        '/main:StabilityChecks','/out:'+str(exe),*['/reference:'+r for r in refs],
        *sorted((root/'host').glob('*.cs')),root/'tests/RecastStability.cs'],check=True)
    subprocess.run([exe,Path(folder)/'fixture'],check=True)
subprocess.run(['node','--check',root/'web/chat.js'],check=True)
subprocess.run(['node',root/'tests/recast_activity.js'],check=True)
