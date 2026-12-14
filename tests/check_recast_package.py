"""Offline checks only: never launch the host, Adobe software or a service."""
import hashlib, io, json, re, sys, zipfile
from pathlib import Path

root = Path(__file__).resolve().parents[1]
version = re.search(r'Version="([0-9.]+)"', (root/'host/BuildInfo.cs').read_text('utf8'))[1]
assert not sys.flags.optimize, 'Run with normal Python assertions'
with zipfile.ZipFile(sys.argv[1]) as z:
    assert z.testzip() is None
    names = z.namelist()
    assert len(set(n.lower() for n in names)) == len(names)
    assert all(n.startswith('RECAST/') and '..' not in n.split('/') for n in names)
    assert not any(re.search(r'Previous-Version|Restore-Taskbar|\.pdb$|\.lib$|\.pyc$|/docs/|/tests/|/settings.json$|/results.json$', n, re.I) for n in names)
    def read(name): return z.read('RECAST/'+name)
    assets = json.loads((root/'scripts/release-assets.json').read_text('utf8'))
    for asset in assets:
        if asset.startswith('uxp/') or asset in ('web/index.html','web/chat.html'):
            continue  # CCX checked below; build injects the UI into these two pages.
        target = asset.replace('vendor/flowith-canvas-cowork/', 'flowith-cowork/', 1)
        assert read(target) == (root/asset).read_bytes(), target
    for name in ('interface.css','interface.js','channel-picker.css','channel-picker.js','taskbar.css'):
        assert read('web/'+name) == (root/'design/ios27'/name).read_bytes(), name
    assert b'href="unified-ui.css"' in read('web/index.html')
    assert b'href="unified-ui.css"' in read('web/chat.html')
    components = json.loads(read('flowith-components.json'))
    assert components['contract'] == 'd59d24a'
    expected = {'Node-LICENSE.txt','flowith-runtime/node.exe'} | {
        n.removeprefix('RECAST/') for n in names if n.startswith('RECAST/flowith-cowork/')}
    assert set(components['files']) == expected
    for name, digest in components['files'].items():
        assert hashlib.sha256(read(name)).hexdigest() == digest, name
    assert read('使用说明.md') == (root/'docs/RECAST.md').read_bytes()
    assert read('hover_sam.py') == (root/'scripts/hover_sam.py').read_bytes()
    assert b'RECAST-Properties.ccx' in read('Install-Properties.cmd')
    for name in ('RECAST.exe','RECAST.8li','updates/RECAST-Updater.exe'):
        assert read(name).startswith(b'MZ')
    assert 'RECAST.exe'.encode('utf-16le') in read('RECAST.8li')
    assert b'com.local.recast.generate' in read('RECAST.8li')
    assert b'PSAIFill.exe' not in read('RECAST.exe')
    channel = json.loads(read('updates/channel.json'))
    assert not channel['repository'] and not channel['publicKeyXml'] and channel['repositoryLocked']
    with zipfile.ZipFile(io.BytesIO(read('RECAST-Properties.ccx'))) as ccx:
        assert ccx.testzip() is None
        panel = [a[4:] for a in assets if a.startswith('uxp/')]
        assert sorted(ccx.namelist()) == sorted(panel)
        for name in panel:
            assert ccx.read(name) == (root/'uxp'/name).read_bytes(), name
        for entry in names:
            if entry.startswith('RECAST/properties/'):
                assert z.read(entry) == ccx.read(entry.removeprefix('RECAST/properties/')), entry
        m = json.loads(ccx.read('manifest.json'))
        assert m['version'] == version and m['id'] == 'com.local.recast.properties'
        assert m['entrypoints'][0]['id'] == 'recast-properties'
        assert 'http://localhost:35867' in m['requiredPermissions']['network']['domains']
        for js in ('panel.js','canvas-material.js'):
            source = ccx.read(js)
            assert b'localhost:35867' in source and b'X-RECAST-Panel' in source and b'.product' in source
        assert ccx.read('panel.js') == read('properties/panel.js')
        assert b'com.local.recast.generate' in ccx.read('panel.js')
    for page in ('web/index.html','web/chat.html','web/image-processing.html','properties/native.html'):
        html = read(page).decode('utf-8-sig')
        for ref in re.findall(r'<(?:link|script)\b[^>]*?\b(?:href|src)="([^"]+)"',html):
            assert read(page.split('/')[0]+'/'+ref), ref
        if page in ('web/index.html','web/chat.html'):
            assert f'name="recast-release" content="{version}"' in html
    print('PASS: RECAST', version, len(names), 'entries; CRC, identity, panel, channel, static assets, component hashes')
