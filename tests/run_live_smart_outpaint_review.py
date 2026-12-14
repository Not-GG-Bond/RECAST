"""Run exactly one paid smart-outpaint sample in an isolated hidden WebView."""
from pathlib import Path
import argparse
import json
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--offline', action='store_true', help='Replay a previously saved raw-2.png without an API request.')
args = parser.parse_args()
BASE = Path(r'D:\PS生成插件缓存文件\.ai-fill-previews\1c2125b250054eba82b5f89f5d4b6449-base.png')
if not BASE.exists():
    raise SystemExit('真实透明底图缺失；未提交 API 请求。')

OUT = ROOT / 'test-results/0397-smart-outpaint-real'
FIXTURE = OUT / 'fixture'
RUNNER = OUT / 'runner'
WEB = FIXTURE / 'web'
for path in (FIXTURE, RUNNER, WEB):
    path.mkdir(parents=True, exist_ok=True)
if not (ROOT / 'build/0397-smart-outpaint-r2/app/PSAIFill.exe').exists():
    raise SystemExit('0.3.97 候选宿主缺失；未提交 API 请求。')

shutil.copy2(BASE, FIXTURE / 'source.png')
shutil.copy2(BASE, FIXTURE / 'mask.png')
(FIXTURE / 'meta.json').write_text(json.dumps({
    'autoExpand': True, 'pixelWidth': 1023, 'pixelHeight': 1023,
    'smartOutpaint': True, 'sample': '2', 'bounds': [0, 0, 1023, 1023],
}, ensure_ascii=False), encoding='utf-8')
shutil.copytree(ROOT / 'build/0397-smart-outpaint-r2/app/web', WEB, dirs_exist_ok=True)

app = ROOT / 'build/0397-smart-outpaint-r2/app'
for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll',
             'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
    shutil.copy2(app / name, RUNNER / name)
compiler = Path(r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe')
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll',
        'System.Windows.Forms.dll', 'System.Security.dll',
        'System.Web.Extensions.dll']
refs += [str(RUNNER / name) for name in (
    'PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll',
    'Microsoft.Web.WebView2.WinForms.dll')]
exe = RUNNER / 'LiveSelectionSeamTests.exe'
subprocess.run([str(compiler), '/nologo', '/platform:x64', '/out:' + str(exe)] +
               ['/r:' + ref for ref in refs] +
               [str(ROOT / 'tests/LiveSelectionSeamTests.cs')], check=True)
if args.offline:
    print('Offline replay only; no API request, Photoshop document or clipboard is used.', flush=True)
else:
    print('Submitting one isolated request to the existing provider/model; no Photoshop document or clipboard is used.', flush=True)
cmd = [str(exe), str(ROOT), str(FIXTURE)] + (['--offline'] if args.offline else [])
subprocess.run(cmd, check=True, timeout=600,
               cwd=RUNNER)
print('Saved original, model response, protected mask, composed patch, and composite preview under ' + str(FIXTURE))
