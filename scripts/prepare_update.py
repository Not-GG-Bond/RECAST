"""Prepare signed GitHub Release assets offline; this tool never publishes.

The private key must be an existing RSA XML key of at least 2048 bits. It is
read only by the independent signer and is never copied to a release folder.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
CSC = Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
REQUIRED = {
    'RECAST.exe', 'RECAST.exe.config', 'RECAST.8li',
    'RECAST-Properties.ccx', 'Microsoft.Web.WebView2.Core.dll',
    'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll',
    'WebView2-LICENSE.txt', 'THIRD_PARTY_NOTICES.md',
    'updates/channel.json', 'updates/RECAST-Updater.exe',
    'web/index.html', 'web/app.js', 'web/chat.html', 'web/chat.js',
    'web/ui.js', 'web/ui-boot.js', 'web/taskbar-layout.js',
    'web/updates.js', 'web/updates.css',
    'presets/user-color.json', 'presets/stainless/SKILL.md',
    'presets/stainless/workflow.json',
}
ROOT_OPTIONAL = {
    'Install-Properties.cmd',
    '使用说明.md', '分辨率对照.md', '验证记录.md',
}
PERSONAL_DIRS = {
    'profile', 'profiles', 'results', 'result', 'output', 'outputs', 'logs',
    'cache', 'userdata', 'user-data', 'webview', 'ebwebview', 'keys',
    'credentials', '.recast-originals', '.ai-fill-originals', '__pycache__', '.git',
}
PERSONAL_NAMES = {
    'settings.json', 'settings.xml', 'settings.ini', 'credentials.json',
    'secrets.json', 'api-key.json', 'api-keys.json', 'api_key.json',
    'api_keys.json', 'private-key.xml', 'private_key.xml',
    'update-signing-private.xml',
}
PRIVATE_EXTENSIONS = {'.pem', '.key', '.pfx', '.p12', '.ppk'}
MAX_EXPANDED = 2 * 1024 ** 3
MAX_PACKAGE = 512 * 1024 ** 2  # UpdateService's download ceiling.
MAX_FILE = 1024 ** 3
MAX_FILES = 10000
MAX_MANIFEST = 1024 ** 2  # UpdateService.Bytes() bounds release manifests to 1 MiB.


def checked_local(value):
    path = Path(os.path.abspath(value))
    if str(path).startswith('\\\\'):
        raise ValueError('Use absolute local disk paths, not UNC paths.')
    for part in (path, *path.parents):
        try:
            attributes = part.lstat()
        except FileNotFoundError:
            continue
        if stat.S_ISLNK(attributes.st_mode) or getattr(attributes, 'st_file_attributes', 0) & 0x400:
            raise ValueError('Release paths cannot traverse links or junctions: ' + str(part))
    return path


def contained(child, parent):
    return child == parent or child.is_relative_to(parent)


def valid_relative(name):
    if len(name) > 220 or '\\' in name or name.startswith('/'):
        raise ValueError('Unsafe release path: ' + name)
    for part in name.split('/'):
        device = part.split('.')[0].upper()
        if (not part or part in ('.', '..') or part.endswith(('.', ' '))
                or any(ord(c) < 32 or c in '<>:"|?*' for c in part)
                or device in {'CON', 'PRN', 'AUX', 'NUL', 'CLOCK$', 'CONIN$', 'CONOUT$'}
                or re.fullmatch(r'(?:COM|LPT)[0-9¹²³]', device)):
            raise ValueError('Unsafe release path: ' + name)


def personal(name):
    parts = name.casefold().split('/')
    return (any(part in PERSONAL_DIRS for part in parts[:-1])
            or parts[-1] in PERSONAL_NAMES
            or Path(parts[-1]).suffix in PRIVATE_EXTENSIONS
            or parts[-1].startswith('previous-version-')
            or re.search(r'(?:^|[_.-])(?:private|secret|credential|api[_-]?key)(?:[_.-]|$)', parts[-1]) is not None)


def release_path(name):
    if personal(name):
        return False
    if name in REQUIRED or name in ROOT_OPTIONAL:
        return True
    if '/' not in name:
        return False
    return name.startswith(('web/', 'presets/'))


def source_files(source, private_key):
    # The current signed-update allowlist does not yet carry Fixed Version
    # browser files. Refuse rather than silently publish an incomplete update.
    if (source / 'WebView2Runtime').exists():
        raise ValueError('This signed-update format does not include the bundled WebView2 Runtime; use a complete manual package until updater support is verified.')
    files, omitted, folded = [], [], set()
    key_hash = digest(private_key)
    for directory, directories, filenames in os.walk(source, followlinks=False):
        folder = Path(directory)
        for child in directories:
            checked_local(folder / child)
        for filename in filenames:
            path = checked_local(folder / filename)
            name = path.relative_to(source).as_posix()
            if not release_path(name):
                omitted.append(name)
                continue
            valid_relative(name)
            if name.casefold() in folded:
                raise ValueError('Release paths have a Windows case collision: ' + name)
            folded.add(name.casefold())
            if not path.is_file():
                raise ValueError('Release entry is not an ordinary file: ' + name)
            if path.stat().st_size > MAX_FILE:
                raise ValueError('Release file exceeds the updater limit: ' + name)
            if digest(path) == key_hash:
                raise ValueError('The private signing key was found in the release source; remove it before packaging.')
            # Also reject a renamed/reformatted key, rather than trusting its name.
            if file_has_private_material(path):
                raise ValueError('Private key material was found in a release asset: ' + name)
            files.append((name, path))
    names = {name for name, _ in files}
    missing = REQUIRED - names
    if missing:
        raise ValueError('Required release files are missing: ' + ', '.join(sorted(missing)))
    if len(files) > MAX_FILES or sum(path.stat().st_size for _, path in files) > MAX_EXPANDED:
        raise ValueError('Release exceeds the updater file-count or expanded-size limit.')
    return sorted(files), sorted(omitted)


def has_private_material(data):
    # XML exported in UTF-16/32 must not evade a renamed-key check.
    readable = data.replace(b'\x00', b'')
    return re.search(br'-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----', readable) or (
        b'<RSAKeyValue' in readable and re.search(br'<D\s*>[^<]+</D>', readable))


def file_has_private_material(path):
    tail = b''
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            content = tail + block
            if has_private_material(content):
                return True
            # The signer bounds complete XML keys to 64 KiB; carry that window
            # across blocks and inspect large assets without reading them whole.
            tail = content[-65536:]
    return False


def digest(path):
    value = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            value.update(block)
    return value.hexdigest()


def compile_tools(folder):
    if not CSC.is_file():
        raise ValueError('The Windows .NET Framework x64 compiler is unavailable: ' + str(CSC))
    source = ROOT / 'updates/ReleaseSigner.cs'
    signer, verifier = folder / 'ReleaseSigner.exe', folder / 'ReleaseVerifier.exe'
    common = [str(CSC), '/nologo', '/platform:x64', '/optimize+', '/r:System.dll', '/r:System.Core.dll', '/r:System.Security.dll', '/r:System.Xml.dll']
    subprocess.run(common + ['/out:' + str(signer), str(source)], check=True)
    subprocess.run(common + ['/define:RELEASE_VERIFY', '/r:System.Web.Extensions.dll',
                   '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
                   '/out:' + str(verifier), str(source), str(ROOT / 'host/UpdatePackage.cs')], check=True)
    return signer, verifier


def public_components(text):
    node = ET.fromstring(text)
    if node.tag != 'RSAKeyValue' or sorted(child.tag for child in node) != ['Exponent', 'Modulus']:
        raise ValueError('The release channel must contain only an RSA public key.')
    return tuple(''.join(node.findtext(name, '').split()) for name in ('Modulus', 'Exponent'))


def publish_instructions(repository, tag, version, package_name):
    return '\n'.join([
        '# 离线发布准备完成', '',
        '本工具没有联网，也没有创建或发布 GitHub Release。', '',
        f'目标仓库：`{repository}`；正式版本标签：`{tag}`。', '',
        '在该仓库的 Releases 页面创建正式发布，并将下面三个文件作为附件上传；附件名保持不变：', '',
        '- `RECAST-update.json`', '- `RECAST-update.json.sig`', f'- `{package_name}`', '',
        '清单与 ZIP 已由独立校验程序验证。上传后不要修改清单、签名或 ZIP；修改任何字节都必须重新生成并签名。', '',
        '发布前确认当前安装版本信任同一签名公钥。私钥留在本机，不上传到 GitHub，不复制到插件目录。', '',
        f'包内路径直接从 `RECAST.exe`、`web/` 等开始，没有 `RECAST/` 顶层。版本：{version}。', '',
    ])


def prepare(args):
    if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9][A-Za-z0-9_.-]{0,99}', args.repository) or args.repository.endswith('.git'):
        raise ValueError('--repository must be a GitHub owner/repo, without a URL or .git suffix.')
    if not re.fullmatch(r'v[0-9]+(?:\.[0-9]+){1,3}', args.tag):
        raise ValueError('--tag must be a stable numeric release tag such as v1.0.0.')
    if any(int(part) > 2147483647 for part in args.tag[1:].split('.')):
        raise ValueError('Version component exceeds the updater range.')
    source, key, output = checked_local(args.source), checked_local(args.private_key), checked_local(args.output)
    if not source.is_dir() or not key.is_file():
        raise ValueError('The release source directory and explicit private-key file must exist.')
    if contained(output, source) or contained(source, output) or contained(key, source) or contained(key, output):
        raise ValueError('Keep release output, source, and private signing key in separate locations.')
    if output.exists():
        raise ValueError('Release output already exists; choose a new folder to preserve the previous artifacts.')
    if key.stat().st_size > 65536:
        raise ValueError('The private signing key is unexpectedly large.')
    notes = checked_local(args.notes_file).read_text('utf-8-sig') if args.notes_file else ''
    if len(notes) > 32768:
        raise ValueError('Release notes must be at most 32768 characters.')
    if has_private_material(notes.encode('utf-8')):
        raise ValueError('Release notes contain private key material; no assets were produced.')
    files, omitted = source_files(source, key)
    channel = json.loads((source / 'updates/channel.json').read_text('utf-8-sig'))
    if channel.get('schema') != 1:
        raise ValueError('The release channel schema must be 1.')
    configured_repository = channel.get('repository', channel.get('repositoryUrl', ''))
    if not isinstance(configured_repository, str):
        raise ValueError('The release channel repository must be a string.')
    configured_repository = configured_repository.strip()
    if configured_repository and configured_repository.casefold() != args.repository.casefold():
        raise ValueError('Release source is pinned to a different GitHub repository.')
    channel_public = public_components(channel.get('publicKeyXml', ''))
    version = args.tag[1:]
    package_name = f'RECAST-update-{version}-Windows-x64.zip'
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.release-prepare-', dir=output.parent) as temporary:
        working = Path(temporary)
        ready = working / 'ready'
        ready.mkdir()
        signer, verifier = compile_tools(working)
        archive = ready / package_name
        hashes = {}
        with zipfile.ZipFile(archive, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as package:
            for name, path in files:
                before = path.stat()
                item = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
                item.create_system = 0
                item.external_attr = 0x20
                item.compress_type = zipfile.ZIP_DEFLATED
                value = hashlib.sha256()
                with path.open('rb') as stream, package.open(item, 'w') as target:
                    for block in iter(lambda: stream.read(1024 * 1024), b''):
                        target.write(block)
                        value.update(block)
                after = path.stat()
                if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
                    raise ValueError('Release source changed during packaging: ' + name)
                hashes[name] = value.hexdigest()
        if archive.stat().st_size > MAX_PACKAGE:
            raise ValueError('Compressed update package exceeds the download limit.')
        if tuple(map(int,version.split('.'))) >= (0,3,92):
            from candidate_checks import verify_release
            verify_release(version,hashes)
        manifest = {
            'schema': 1, 'version': version, 'platform': 'windows-x64',
            'packageUrl': f'https://github.com/{args.repository}/releases/download/{args.tag}/{package_name}',
            'size': archive.stat().st_size, 'sha256': digest(archive),
            'notes': notes, 'files': hashes,
            'nativeSha256': hashes['RECAST.8li'], 'panelSha256': hashes['RECAST-Properties.ccx'],
        }
        manifest_path, signature_path = ready / 'RECAST-update.json', ready / 'RECAST-update.json.sig'
        manifest_bytes = (json.dumps(manifest, ensure_ascii=False, indent=2) + '\n').encode('utf-8')
        if len(manifest_bytes) > MAX_MANIFEST:
            raise ValueError('Release manifest exceeds the 1 MiB client download limit.')
        manifest_path.write_bytes(manifest_bytes)
        public_key = working / 'public-key.xml'
        subprocess.run([str(signer), '--private-key', str(key), '--manifest', str(manifest_path),
                        '--signature', str(signature_path), '--public-key', str(public_key)], check=True)
        if public_components(public_key.read_text('utf-8')) != channel_public:
            raise ValueError('Signing private key does not match the public key pinned in updates/channel.json.')
        subprocess.run([str(verifier), '--manifest', str(manifest_path), '--signature', str(signature_path),
                        '--package', str(archive), '--public-key', str(public_key), '--repository', args.repository], check=True)
        (ready / '发布说明.md').write_text(publish_instructions(args.repository, args.tag, version, package_name), encoding='utf-8')
        os.rename(ready, output)
    print('Offline release assets prepared and verified:', output)
    print('Published assets: RECAST-update.json, RECAST-update.json.sig, ' + package_name)
    print(f'Packaged {len(files)} official files; excluded {len(omitted)} non-release files. No network or publishing action was performed.')
    return output


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--repository', required=True, help='GitHub owner/repo; no network lookup is performed')
    parser.add_argument('--tag', required=True, help='Stable tag such as v1.0.0')
    parser.add_argument('--private-key', required=True, help='Explicit path to the existing RSA XML private key')
    parser.add_argument('--output', required=True, help='New local output directory')
    parser.add_argument('--notes-file', help='Optional UTF-8 release notes file')
    parser.add_argument('--source', default=str(ROOT / 'dist'/re.search(r'Version="([0-9.]+)"', (ROOT/'host/BuildInfo.cs').read_text('utf8'))[1]/'RECAST'), help='Built plugin folder (default: dist/<version>/RECAST)')
    try:
        prepare(parser.parse_args(argv))
        return 0
    except (ValueError, OSError, ET.ParseError, subprocess.CalledProcessError, zipfile.BadZipFile) as error:
        print('Release preparation failed: ' + str(error), file=sys.stderr)
        return 1


if __name__ == '__main__':
    raise SystemExit(main())
