import json
import hashlib
import re
from pathlib import Path
import shutil
import struct
import subprocess
import zipfile
import argparse
import webview_runtime_package

arguments = argparse.ArgumentParser()
arguments.add_argument('--deps', type=Path, help='Local Zig and WebView2 SDK cache')
arguments.add_argument('--destination', type=Path, help='New, empty release directory')
arguments.add_argument('--webview-runtime', help='Extracted official Microsoft Fixed Version x64 runtime folder')
arguments.add_argument('--webview-runtime-license', help='Redistribution license supplied with the Microsoft Runtime')
args = arguments.parse_args()
if bool(args.webview_runtime) != bool(args.webview_runtime_license):
    arguments.error('--webview-runtime and --webview-runtime-license must be supplied together')
runtime_bundle = webview_runtime_package.prepare(args.webview_runtime, args.webview_runtime_license) if args.webview_runtime else None

ROOT = Path(__file__).resolve().parents[1]
DEPS = args.deps.resolve() if args.deps else ROOT / '.deps'
version_match = re.search(r'public const string Version\s*=\s*"([0-9]+(?:\.[0-9]+){2})"', (ROOT/'host/BuildInfo.cs').read_text('utf-8'))
if not version_match:
    raise RuntimeError('BuildInfo.Version is missing or invalid')
VERSION = version_match.group(1)
DIST = args.destination.resolve() if args.destination else ROOT / 'dist' / VERSION
if DIST.exists():
    raise FileExistsError('Choose a new release directory: '+str(DIST))
OUT = DIST / 'RECAST'
BUILD = DIST / 'build'
archive = DIST / ('RECAST-'+VERSION+'-Windows-x64.zip')
OUT.mkdir(parents=True)
BUILD.mkdir()
component = json.loads((ROOT/'native/PiPLs.json').read_text('utf-8'))['PiPLs'][0]
component_version = '.'.join(str(component['ComponentVersion'+k]) for k in ('ShortNum','MinorRevNum','DotRevNum'))
if component_version != VERSION:
    raise RuntimeError('Native plugin version must match BuildInfo.Version')

def resource(kind, name, data):
    def ident(value):
        return struct.pack('<HH', 0xffff, value) if isinstance(value, int) else (value+'\0').encode('utf-16le')
    head = ident(kind) + ident(name)
    head += b'\0' * (-len(head) % 4)
    head += struct.pack('<IHHII', 0, 0x1030, 0x409, 0, 0)
    output = struct.pack('<II', len(data), len(head)+8) + head + data
    return output + b'\0' * (-len(output) % 4)

res = BUILD / 'plugin.res'
res.write_bytes(resource(0,0,b'') + resource('JSON','JSON_PIPL',(ROOT/'native/PiPLs.json').read_bytes()))
zig = next(DEPS.glob('zig-*/zig.exe'))
subprocess.run([str(zig),'c++','-target','x86_64-windows-gnu','-shared','-O2',
                '-static','-o',str(BUILD/'RECAST.8li'),
                str(ROOT/'native/launcher.cpp'),str(res),'-luser32'],check=True)
shutil.copy2(BUILD/'RECAST.8li',OUT/'RECAST.8li')
csc = Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
webview = DEPS/'webview2'
refs = [str(csc.parent/'WPF'/dll) for dll in ('UIAutomationClient.dll','UIAutomationTypes.dll','WindowsBase.dll')] + ['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',
        'System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll',
        'System.IO.Compression.dll','System.IO.Compression.FileSystem.dll',
        str(webview/'lib/net462/Microsoft.Web.WebView2.Core.dll'),
        str(webview/'lib/net462/Microsoft.Web.WebView2.WinForms.dll')]
subprocess.run([str(csc),'/nologo','/target:winexe','/platform:x64','/optimize+',
                '/win32manifest:'+str(ROOT/'host/app.manifest'),
                '/out:'+str(OUT/'RECAST.exe')] + ['/reference:'+x for x in refs] +
               [str(x) for x in (ROOT/'host').glob('*.cs')], check=True)
update_out = OUT/'updates'
update_out.mkdir(exist_ok=True)
channel = json.loads((ROOT/'updates/channel.json').read_text('utf-8-sig'))
if channel.get('repository') or channel.get('publicKeyXml') or not channel.get('repositoryLocked'):
    # Online releases require an independently configured signing channel.
    if not channel.get('repository') or not channel.get('publicKeyXml', '').startswith('<RSAKeyValue>') or '<D>' in channel['publicKeyXml']:
        raise RuntimeError('The update channel must contain only a valid public key')
shutil.copy2(ROOT/'updates/channel.json', update_out/'channel.json')
subprocess.run([str(csc),'/nologo','/target:winexe','/platform:x64','/optimize+',
                '/win32manifest:'+str(ROOT/'host/app.manifest'),
                '/out:'+str(update_out/'RECAST-Updater.exe'),
                '/reference:System.dll','/reference:System.Core.dll',
                '/reference:System.Web.Extensions.dll','/reference:System.Security.dll',
                '/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll',
                str(ROOT/'host/UpdatePackage.cs'),str(ROOT/'updates/Updater.cs')],check=True)
for name in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:
    shutil.copy2(webview/'lib/net462'/name,OUT/name)
shutil.copy2(webview/'build/native/x64/WebView2Loader.dll',OUT/'WebView2Loader.dll')
shutil.copy2(webview/'LICENSE.txt',OUT/'WebView2-LICENSE.txt')
if runtime_bundle:
    webview_runtime_package.package(runtime_bundle, OUT)
# Only explicitly listed static resources enter a release or the embedded CCX.
assets = json.loads((ROOT/'scripts/release-assets.json').read_text('utf8'))
def asset_files(folder):
    for name in assets:
        if not name.startswith(folder+'/'):
            continue
        source = (ROOT/name).resolve(strict=True)
        if not source.is_relative_to(ROOT/folder) or not source.is_file() or source != ROOT/name or '..' in Path(name).parts:
            raise ValueError('Invalid release asset: '+name)
        yield source.relative_to(ROOT/folder).as_posix(), source

def copy_assets(folder, target):
    for relative, source in asset_files(folder):
        dest = target/relative
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, dest)

flowith_vendor=ROOT/'vendor/flowith-canvas-cowork'
if (flowith_vendor/'VERSION').read_text('utf-8').strip()!='d59d24a':
    raise RuntimeError('The Flowith Cowork CLI contract must remain pinned to d59d24a')
copy_assets('vendor/flowith-canvas-cowork',OUT/'flowith-cowork')
node=subprocess.run(['node','--version'],capture_output=True,text=True,check=True).stdout.strip()
match=re.fullmatch(r'v(\d+)\.(\d+)\.(\d+)',node)
if not match or (int(match.group(1)),int(match.group(2)))<(22,18):
    raise RuntimeError('Flowith Cowork requires Node.js 22.18 or newer; found '+node)
node_exe=Path(shutil.which('node')).resolve()
node_dir=node_exe.parent
runtime=OUT/'flowith-runtime';runtime.mkdir(exist_ok=True)
shutil.copy2(node_exe,runtime/'node.exe')
node_license=node_dir/'LICENSE'
if not node_license.is_file():
    raise RuntimeError('Could not locate the Node.js license beside the runtime.')
shutil.copy2(node_license,OUT/'Node-LICENSE.txt')
if subprocess.run([str(runtime/'node.exe'),'--version'],capture_output=True,text=True,check=True).stdout.strip()!=node:
    raise RuntimeError('Bundled Node.js runtime failed its self-check.')
for name in ('index.html', 'app.js', 'edit-context.js', 'selection-alpha.js', 'selection-transition.js', 'image-geometry.js', 'patch-compose.js', 'image-normalizer.js', 'image-processing.js', 'image-processing.html', 'patch-match.js', 'updates.js', 'updates.css'):
    if not (ROOT/'web'/name).is_file():
        raise RuntimeError('Required web resource is missing: '+name)
copy_assets('web',OUT/'web')
shutil.copy2(ROOT/'scripts/hover_sam.py',OUT/'hover_sam.py')
for name in ('interface.css', 'interface.js', 'channel-picker.css', 'channel-picker.js'):
    shutil.copy2(ROOT/'design/ios27'/name, OUT/'web'/name)
for name in ('index.html', 'chat.html'):
    page = OUT/'web'/name
    html = page.read_text('utf-8-sig')
    html = html.replace('<head>', '<head><meta name="recast-release" content="'+VERSION+'">', 1)
    html = html.replace('</head>', '<link rel="stylesheet" href="interface.css"><link rel="stylesheet" href="channel-picker.css"></head>', 1)
    if name == 'chat.html':
        html = html.replace('<link rel="stylesheet" href="creation.css">', '')
        html = html.replace('</head>', '<link rel="stylesheet" href="creation.css"></head>', 1)
    if name == 'index.html':
        html = html.replace('</head>', '<link rel="stylesheet" href="taskbar.css"></head>', 1)
    html = html.replace('</head>', '<link rel="stylesheet" href="unified-ui.css"></head>', 1)
    html = html.replace('</body>', '<script src="interface.js"></script><script src="channel-picker.js"></script></body>', 1)
    html = html.replace('<script src="canvas-glass.js"></script>', '')
    page.write_text(html, 'utf-8')
    packaged = page.read_text('utf-8')
    required = [
        '<meta name="recast-release" content="'+VERSION+'">',
        'href="interface.css"',
        'href="channel-picker.css"',
        'src="interface.js"',
        'src="channel-picker.js"',
        'href="unified-ui.css"',
    ]
    if name == 'index.html':
        required.append('href="taskbar.css"')
    if not all(item in packaged for item in required):
        raise RuntimeError('The production '+name+' page is missing its release UI integration.')
shutil.copy2(ROOT/'design/ios27/taskbar.css', OUT/'web/taskbar.css')
copy_assets('presets',OUT/'presets')
panel_version=json.loads((ROOT/'uxp/manifest.json').read_text('utf-8'))['version']
if panel_version != VERSION or not re.search(r'PanelVersion="'+re.escape(panel_version)+r'"', (ROOT/'host/PanelInstaller.cs').read_text('utf-8')):
    raise RuntimeError('UXP, panel installer and host versions must match')
panel_archive=OUT/'RECAST-Properties.ccx'
panel_files=dict(asset_files('uxp'))
# The built-in result window uses the same controller/renderer and result store,
# without Adobe registration. The optional CCX remains available for docking.
native_properties = OUT/'properties'
native_properties.mkdir(exist_ok=True)
for name in ('native.html','native-platform.js','controller.js','panel.js','panel.css','ios-panel.css','design-panel.css'):
    shutil.copy2(ROOT/'uxp'/name,native_properties/name)
copy_assets('uxp/icons',native_properties/'icons')
with zipfile.ZipFile(panel_archive,'x',zipfile.ZIP_DEFLATED) as z:
    for name,path in sorted(panel_files.items()):z.write(path,name)
shutil.copy2(ROOT/'THIRD_PARTY_NOTICES.md',OUT/'THIRD_PARTY_NOTICES.md')
shutil.copy2(ROOT/'docs/RECAST.md',OUT/'使用说明.md')
for name in ('Install-Properties.cmd','Flowith-Service-Client.ps1','Flowith-Private-Network.ps1','Restore-InstallSnapshot.ps1'):
    (OUT/name).write_text((ROOT/'scripts'/name).read_text('utf-8-sig'),encoding='utf-8-sig' if name.endswith('.ps1') else 'utf-8')
(OUT/'RECAST.exe.config').write_text('<?xml version="1.0"?><configuration><startup useLegacyV2RuntimeActivationPolicy="true"><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8"/></startup></configuration>')
component_files=[OUT/'flowith-runtime/node.exe',OUT/'Node-LICENSE.txt',*list((OUT/'flowith-cowork').rglob('*'))]
(OUT/'flowith-components.json').write_text(json.dumps({'contract':'d59d24a','node':node,'files':{p.relative_to(OUT).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in component_files if p.is_file()}},indent=2),encoding='utf-8')
with zipfile.ZipFile(archive,'x',zipfile.ZIP_DEFLATED) as z:
    for path in OUT.rglob('*'):
        if path.is_file() and 'test-results' not in path.relative_to(OUT).parts:z.write(path,path.relative_to(OUT.parent))
print('Built:',archive)
