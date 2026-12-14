"""Package an explicitly supplied Microsoft Fixed Version x64 runtime.

This does not download/install a browser, use an Edge user profile, or claim
that the other plugin dependencies (notably Adobe UXP registration) are solved.
"""
from pathlib import Path
import hashlib
import json
import os
import shutil
import stat
import struct


def digest(path):
    hasher = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            hasher.update(block)
    return hasher.hexdigest()


def ordinary_path(path):
    path = Path(os.path.abspath(path))
    for part in (path, *path.parents):
        if not part.exists():
            continue
        info = part.lstat()
        if stat.S_ISLNK(info.st_mode) or getattr(info, 'st_file_attributes', 0) & 0x400:
            raise ValueError('Runtime paths must not traverse links or junctions: ' + str(part))
    return path


def amd64_pe(path):
    with path.open('rb') as stream:
        if stream.read(2) != b'MZ':
            raise ValueError('Runtime executable is not a Windows PE: ' + path.name)
        stream.seek(0x3c)
        offset = stream.read(4)
        if len(offset) != 4:
            raise ValueError('Truncated runtime executable: ' + path.name)
        stream.seek(struct.unpack('<I', offset)[0])
        header = stream.read(6)
        if header != b'PE\0\0\x64\x86':
            raise ValueError('The plugin requires a Fixed Version x64 runtime: ' + path.name)


def inventory(folder):
    folder = ordinary_path(folder)
    if not folder.is_dir():
        raise ValueError('Supply the extracted official Fixed Version runtime folder.')
    files = {}
    # Official Fixed Version x64 distributions also ship these two read-only
    # interop assemblies. EBWebView is otherwise a common writable profile
    # root; allow the exact release files, not the entire directory tree.
    release_interop = {
        'ebwebview/x64/embeddedbrowserwebview.dll',
        'ebwebview/x86/embeddedbrowserwebview.dll',
    }
    for directory, dirs, names in os.walk(folder, followlinks=False):
        for child in dirs:
            entry = ordinary_path(Path(directory) / child)
            relative = entry.relative_to(folder).as_posix().casefold()
            parts = set(relative.split('/'))
            if parts & {'userdata', 'user data', 'default', 'profile 1', 'cache', 'crashpad'}:
                raise ValueError('Runtime contains writable browser/profile data: ' + relative)
            if 'ebwebview' in parts and relative not in {'ebwebview', 'ebwebview/x64', 'ebwebview/x86'}:
                raise ValueError('Runtime contains unknown EBWebView profile data: ' + relative)
        for name in names:
            path = ordinary_path(Path(directory) / name)
            relative = path.relative_to(folder).as_posix()
            # A Fixed Version distribution is browser code/resources, never a
            # machine's installed Edge tree with its writable browser profile.
            parts = set(relative.casefold().split('/'))
            if parts & {'userdata', 'user data', 'default', 'profile 1', 'cache', 'crashpad'} or ('ebwebview' in parts and relative.casefold() not in release_interop):
                raise ValueError('Runtime contains writable browser/profile data: ' + relative)
            if not path.is_file():
                raise ValueError('Runtime entry is not a regular file: ' + relative)
            files[relative] = digest(path)
    required = {'msedgewebview2.exe', 'msedge.dll', 'icudtl.dat', 'resources.pak'}
    folded = {name.casefold(): name for name in files}
    missing = required - folded.keys()
    if missing or not any(name.startswith('locales/') and name.endswith('.pak') for name in folded):
        raise ValueError('Fixed Version runtime is incomplete; missing browser code/resources: ' + ', '.join(sorted(missing)))
    for name in ('msedgewebview2.exe', 'msedge.dll'):
        amd64_pe(folder / folded[name])
    return files


def prepare(source, license_file):
    """Read-only preflight, before the main build mutates dist."""
    folder = ordinary_path(source)
    license_path = ordinary_path(license_file)
    files = inventory(folder)
    if not license_path.is_file() or license_path.stat().st_size == 0:
        raise ValueError('Supply the Microsoft Runtime redistribution license, not the SDK loader license.')
    return folder, license_path, files


def package(prepared, output):
    """Output must be a fresh build target; never mix runtime versions."""
    folder, license_path, expected = prepared
    output = ordinary_path(output)
    target = output / 'WebView2Runtime'
    if folder == output or folder.is_relative_to(output) or output.is_relative_to(folder):
        raise ValueError('Runtime source and release output must be independent directories.')
    # Verify source again after preflight: hashes must describe copied bytes.
    if inventory(folder) != expected:
        raise ValueError('Runtime source changed after preflight.')
    output.mkdir(parents=True, exist_ok=True)
    if target.exists():
        if inventory(target) != expected:
            raise ValueError('Different runtime bytes remain in output; use a fresh build directory to avoid mixing versions.')
    else:
        shutil.copytree(folder, target)
    actual = inventory(target)
    if actual != expected:
        raise ValueError('Packaged runtime bytes differ from the preflight inventory.')
    shutil.copy2(license_path, output / 'WebView2-Runtime-LICENSE.txt')
    manifest = {'architecture': 'x64', 'kind': 'FixedVersion',
                'files': actual,
                'licenseSha256': digest(output / 'WebView2-Runtime-LICENSE.txt'),
                'verified': 'file completeness, PE architecture and byte identity only; startup not tested'}
    (output / 'webview-runtime-components.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding='utf-8')
    return manifest
