"""Exercise rollback against synthetic directories only; never stop/start a host."""
from pathlib import Path
import hashlib
import json
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results' / 'restore-snapshot-20261211'
OUT.mkdir(parents=True, exist_ok=True)
checks = 0


def digest(data):
    return hashlib.sha256(data).hexdigest()


def fixture(base):
    target, snapshot = base / '插件 空格', base / 'snapshot'
    target.mkdir(); snapshot.mkdir()
    old = {'PSAIFill.exe': b'fake old host', 'web/app.js': b'old script'}
    current = {'PSAIFill.exe': b'fake new host', 'web/app.js': b'new script', 'new.bin': b'new file'}
    for name, value in {**current, 'user-draft.json': b'keep current user data'}.items():
        path = target / name; path.parent.mkdir(parents=True, exist_ok=True); path.write_bytes(value)
    archive = snapshot / 'installed-files.zip'
    with zipfile.ZipFile(archive, 'w') as z:
        for name, value in old.items():
            z.writestr(name, value)
    record = {'target': str(target), 'archiveSha256': digest(archive.read_bytes()),
              'files': {name: digest(value) for name, value in old.items()}}
    (snapshot / 'manifest.json').write_text(json.dumps(record, ensure_ascii=False), encoding='utf-8')
    deployed = base / 'deployment.json'
    deployed.write_text(json.dumps({'target': str(target), 'files': {
        name: digest(value) for name, value in current.items()}}, ensure_ascii=False), encoding='utf-8')
    return target, snapshot, deployed, record, old


def run(snapshot, deployed):
    result = subprocess.run(['powershell.exe', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
        '-File', str(ROOT / 'scripts/Restore-InstallSnapshot.ps1'), '-Snapshot', str(snapshot),
        '-DeployedManifest', str(deployed)], capture_output=True)
    return result.returncode, (result.stdout + result.stderr).decode('utf-8', errors='replace')


def files(target):
    return {p.relative_to(target).as_posix(): p.read_bytes() for p in target.rglob('*') if p.is_file()}


def check(condition, label):
    global checks
    assert condition, label
    checks += 1
    print('PASS: ' + label)


with tempfile.TemporaryDirectory(prefix='synthetic-', dir=OUT) as temp:
    base = Path(temp)
    for case in ['success', 'changed-added', 'changed-existing', 'bad-archive', 'escape', 'wrong-target']:
        folder = base / case; folder.mkdir()
        target, snapshot, deployed, record, old = fixture(folder)
        if case == 'changed-added':
            (target / 'new.bin').write_bytes(b'user changed added file')
        if case == 'changed-existing':
            (target / 'web/app.js').write_bytes(b'user changed existing file')
        if case == 'bad-archive':
            record['archiveSha256'] = '0' * 64
        if case == 'escape':
            record['files']['../outside.txt'] = digest(b'escape')
        if case == 'wrong-target':
            data = json.loads(deployed.read_text(encoding='utf-8')); data['target'] = str(base / 'other')
            deployed.write_text(json.dumps(data, ensure_ascii=False), encoding='utf-8')
        (snapshot / 'manifest.json').write_text(json.dumps(record, ensure_ascii=False), encoding='utf-8')
        before = files(target)
        code, output = run(snapshot, deployed)
        (OUT / (case + '.log')).write_text(output, encoding='utf-8')
        if case == 'success':
            check(code == 0 and files(target) == {**old, 'user-draft.json': b'keep current user data'},
                  'restore verifies old bytes, removes only deployment additions, and preserves unrelated user data')
        else:
            check(code != 0 and before == files(target), case + ' fails before touching target files')
print('Checks: %s; synthetic files only, no real installation or process changes.' % checks)
