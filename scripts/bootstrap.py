"""Fetch the public Adobe headers and pinned, portable native build tools."""
import concurrent.futures
import hashlib
import json
from pathlib import Path
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parents[1]
DEPS = ROOT / '.deps'
DEPS.mkdir(exist_ok=True)

def get(url):
    with urllib.request.urlopen(url, timeout=60) as response:
        return response.read()

def fetch(url, target):
    target = Path(target)
    if not target.exists():
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(get(url))
    return target

def sdk():
    repo = 'https://api.github.com/repos/AdobeDocs/photoshop-cpp-sdk'
    commit_file = DEPS / 'adobe-commit.txt'
    if not commit_file.exists():
        commit_file.write_text(json.loads(get(repo + '/commits/main'))['sha'])
    commit = commit_file.read_text().strip()
    tree = json.loads(get(repo + '/git/trees/' + commit + '?recursive=1'))['tree']
    paths = [x['path'] for x in tree if x['type'] == 'blob' and (
        x['path'].startswith('pluginsdk/photoshopapi/') or
        x['path'] in ['LICENSE.md',
          'pluginsdk/samplecode/automation/getter/common/Getter.cpp',
          'pluginsdk/samplecode/automation/getter/win/Getter.rc',
          'pluginsdk/samplecode/automation/textauto/common/TextAuto.cpp',
          'pluginsdk/samplecode/automation/textauto/win/TextAuto.rc',
          'pluginsdk/samplecode/automation/listener/mac/ListenerUIMac.r'])]
    def one(path):
        return fetch('https://raw.githubusercontent.com/AdobeDocs/photoshop-cpp-sdk/' + commit + '/' + path,
                     DEPS / 'adobe' / path)
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        list(pool.map(one, paths))
    print('Adobe headers ready:', commit, len(paths), flush=True)

def zig():
    version = '0.14.1'
    info = json.loads(get('https://ziglang.org/download/index.json'))[version]['x86_64-windows']
    archive = fetch(info['tarball'], DEPS / 'zig.zip')
    if hashlib.sha256(archive.read_bytes()).hexdigest() != info['shasum']:
        raise RuntimeError('Zig archive SHA256 mismatch')
    folder = DEPS / Path(info['tarball']).stem
    if not (folder / 'zig.exe').exists():
        with zipfile.ZipFile(archive) as z:
            z.extractall(DEPS)
    print('Zig ready:', folder, flush=True)

def webview():
    version = '1.0.2903.40'
    archive = fetch('https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/' + version +
                    '/microsoft.web.webview2.' + version + '.nupkg', DEPS / 'webview2.zip')
    folder = DEPS / 'webview2'
    if not (folder / 'build/native/include/WebView2.h').exists():
        with zipfile.ZipFile(archive) as z:
            z.extractall(folder)
    print('WebView2 SDK ready:', version, flush=True)

if __name__ == '__main__':
    with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool:
        futures = [pool.submit(task) for task in [sdk, zig, webview]]
        for future in concurrent.futures.as_completed(futures):
            future.result()
