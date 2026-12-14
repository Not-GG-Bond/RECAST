"""Offline release preparation and real standalone RSA/ZIP verification tests."""
import argparse
from contextlib import redirect_stdout
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import shutil
import subprocess
import sys
import unittest
from unittest.mock import patch
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('prepare_update', ROOT / 'scripts/prepare_update.py')
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)


class ReleasePreparationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.artifacts = ROOT / 'test-results' / ('release-prep-' + uuid.uuid4().hex[:8])
        cls.artifacts.mkdir()
        cls.keys = cls.artifacts / 'fixture-keys'
        helper = cls.artifacts / 'ReleaseSigningFixtures.exe'
        subprocess.run([str(release.CSC), '/nologo', '/platform:x64', '/out:' + str(helper),
                        str(ROOT / 'tests/ReleaseSigningFixtures.cs')], check=True)
        subprocess.run([str(helper), str(cls.keys)], check=True)
        cls.signer, cls.verifier = release.compile_tools(cls.artifacts)

    def setUp(self):
        self.folder = self.artifacts / self._testMethodName
        self.source = self.folder / 'source'
        self.source.mkdir(parents=True)
        for name in release.REQUIRED:
            self.write(name, ('fixture asset ' + name).encode('utf-8'))
        self.write('updates/channel.json', json.dumps({
            'schema': 1, 'repository': '',
            'publicKeyXml': (self.keys / 'correct-public.xml').read_text('utf-8'),
        }).encode('utf-8'))
        self.write('web/nested/new-feature.js', b'window.futureFeature = true;')
        self.write('presets/new-complete-preset/data.bin', b'complete new preset')
        self.notes = self.folder / 'notes.md'
        self.notes.write_text('更新体验与本地回退。\n第二行保持原样。', encoding='utf-8')
        self.output = self.folder / 'release'
        self.args = argparse.Namespace(repository='fixture-owner/ai-fill', tag='v0.3.59',
                                       private_key=str(self.keys / 'correct-private.xml'),
                                       output=str(self.output), source=str(self.source), notes_file=str(self.notes))

    def write(self, name, data):
        path = self.source / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)

    def prepare(self):
        with patch.object(release, 'compile_tools', return_value=(self.signer, self.verifier)), redirect_stdout(io.StringIO()):
            return release.prepare(self.args)

    def verify(self, public='correct', repository=None):
        return subprocess.run([str(self.verifier), '--manifest', str(self.output / 'AI-Fill-update.json'),
                               '--signature', str(self.output / 'AI-Fill-update.json.sig'),
                               '--package', str(self.output / 'AI-Fill-update-0.3.59-Windows-x64.zip'),
                               '--public-key', str(self.keys / (public + '-public.xml')),
                               '--repository', repository or self.args.repository], capture_output=True)

    def resign(self):
        signature = self.output / 'AI-Fill-update.json.sig'
        signature.unlink()
        public = self.folder / ('derived-public-' + uuid.uuid4().hex + '.xml')
        subprocess.run([str(self.signer), '--private-key', self.args.private_key,
                        '--manifest', str(self.output / 'AI-Fill-update.json'), '--signature', str(signature),
                        '--public-key', str(public)], check=True, capture_output=True)

    def rewrite_zip(self, change):
        archive = self.output / 'AI-Fill-update-0.3.59-Windows-x64.zip'
        with zipfile.ZipFile(archive) as package:
            files = {name: package.read(name) for name in package.namelist()}
        change(files)
        with zipfile.ZipFile(archive, 'w', zipfile.ZIP_DEFLATED) as package:
            for name, data in files.items():
                package.writestr(name, data)
        path = self.output / 'AI-Fill-update.json'
        manifest = json.loads(path.read_text('utf-8'))
        manifest['sha256'] = hashlib.sha256(archive.read_bytes()).hexdigest()
        manifest['size'] = archive.stat().st_size
        path.write_text(json.dumps(manifest, ensure_ascii=False), encoding='utf-8')
        self.resign()

    def test_complete_source_and_exact_protocol(self):
        self.prepare()
        self.assertEqual(self.verify().returncode, 0)
        self.assertEqual({p.name for p in self.output.iterdir()}, {
            'AI-Fill-update.json', 'AI-Fill-update.json.sig',
            'AI-Fill-update-0.3.59-Windows-x64.zip', '发布说明.md'})
        raw = (self.output / 'AI-Fill-update.json').read_bytes()
        self.assertFalse(raw.startswith(b'\xef\xbb\xbf'))
        manifest = json.loads(raw)
        self.assertEqual(manifest['schema'], 1)
        self.assertEqual(manifest['version'], '0.3.59')
        self.assertEqual(manifest['platform'], 'windows-x64')
        self.assertEqual(manifest['packageUrl'], 'https://github.com/fixture-owner/ai-fill/releases/download/v0.3.59/AI-Fill-update-0.3.59-Windows-x64.zip')
        self.assertEqual(manifest['notes'], self.notes.read_text('utf-8'))
        self.assertEqual(manifest['nativeSha256'], manifest['files']['AI Fill.8li'])
        self.assertEqual(manifest['panelSha256'], manifest['files']['AI-Fill-Properties.ccx'])
        archive = self.output / 'AI-Fill-update-0.3.59-Windows-x64.zip'
        self.assertEqual(manifest['size'], archive.stat().st_size)
        self.assertEqual(manifest['sha256'], hashlib.sha256(archive.read_bytes()).hexdigest())
        with zipfile.ZipFile(archive) as package:
            self.assertEqual(set(package.namelist()), set(manifest['files']))
            self.assertTrue(all(not name.startswith('AI-Fill/') for name in package.namelist()))
            for name in package.namelist():
                self.assertEqual(hashlib.sha256(package.read(name)).hexdigest(), manifest['files'][name])
            self.assertIn('web/nested/new-feature.js', package.namelist())
            self.assertIn('presets/new-complete-preset/data.bin', package.namelist())
            private = Path(self.args.private_key).read_bytes()
            self.assertTrue(all(private not in package.read(name) for name in package.namelist()))
        self.assertTrue(all(private not in path.read_bytes() for path in self.output.iterdir()))
        self.assertIn('没有联网', (self.output / '发布说明.md').read_text('utf-8'))

    def test_personal_keys_results_and_build_debris_are_excluded(self):
        excluded = ['Previous-Version-0.3.45.zip', 'AI Fill.pdb', 'launcher.lib',
                    'settings.json', 'profile/settings.json', 'profiles/default/settings.json',
                    'results/original.png', 'updates/keys/private.xml', 'updates/staged/package.zip',
                    'web/cache/image.png', 'web/keys/token.json', 'web/settings.json',
                    'presets/api-key.json', 'presets/results/image.png', 'web/certificate.pfx']
        for name in excluded:
            self.write(name, b'not an official asset')
        self.prepare()
        with zipfile.ZipFile(self.output / 'AI-Fill-update-0.3.59-Windows-x64.zip') as package:
            self.assertFalse(set(package.namelist()) & set(excluded))
        self.assertEqual(self.verify().returncode, 0)

    def test_manifest_exact_bytes_are_signed(self):
        self.prepare()
        path = self.output / 'AI-Fill-update.json'
        path.write_bytes(path.read_bytes() + b' ')
        self.assertNotEqual(self.verify().returncode, 0)

    def test_forged_signature_is_rejected(self):
        self.prepare()
        self.assertNotEqual(self.verify(public='other').returncode, 0)

    def test_modified_zip_is_rejected(self):
        self.prepare()
        path = self.output / 'AI-Fill-update-0.3.59-Windows-x64.zip'
        path.write_bytes(path.read_bytes() + b'tampered')
        self.assertNotEqual(self.verify().returncode, 0)

    def test_signed_archive_still_checks_each_file_hash(self):
        self.prepare()
        self.rewrite_zip(lambda files: files.__setitem__('web/app.js', b'modified but archive re-signed'))
        self.assertNotEqual(self.verify().returncode, 0)

    def test_signed_archive_missing_file_is_rejected(self):
        self.prepare()
        self.rewrite_zip(lambda files: files.pop('web/app.js'))
        self.assertNotEqual(self.verify().returncode, 0)

    def test_signed_archive_extra_file_is_rejected(self):
        self.prepare()
        self.rewrite_zip(lambda files: files.__setitem__('unexpected.exe', b'extra executable'))
        self.assertNotEqual(self.verify().returncode, 0)

    def test_verifier_rejects_different_repository(self):
        self.prepare()
        self.assertNotEqual(self.verify(repository='other-owner/repo').returncode, 0)

    def test_missing_essential_asset_never_commits_release(self):
        for name in ['PSAIFill.exe', 'updates/AI-Fill-Updater.exe', 'web/updates.js', 'presets/user-color.json']:
            path = self.source / name
            data = path.read_bytes()
            path.unlink()
            with self.assertRaisesRegex(ValueError, 'Required release files'):
                self.prepare()
            self.assertFalse(self.output.exists())
            path.write_bytes(data)

    def test_mismatched_signing_key_never_commits_release(self):
        self.args.private_key = str(self.keys / 'other-private.xml')
        with self.assertRaisesRegex(ValueError, 'does not match'):
            self.prepare()
        self.assertFalse(self.output.exists())

    def test_weak_signing_key_is_rejected(self):
        self.args.private_key = str(self.keys / 'weak-private.xml')
        with self.assertRaises(subprocess.CalledProcessError):
            self.prepare()
        self.assertFalse(self.output.exists())

    def test_renamed_private_key_in_web_never_commits_release(self):
        self.write('web/innocent.xml', Path(self.args.private_key).read_bytes())
        with self.assertRaisesRegex(ValueError, 'private signing key'):
            self.prepare()
        self.assertFalse(self.output.exists())

    def test_private_key_in_notes_is_rejected(self):
        self.notes.write_bytes(Path(self.args.private_key).read_bytes())
        with self.assertRaisesRegex(ValueError, 'private key material'):
            self.prepare()
        self.assertFalse(self.output.exists())

    def test_private_key_hidden_in_large_asset_is_rejected(self):
        key = Path(self.args.private_key).read_bytes()
        self.write('web/large-asset.bin', b'\x00' * (5 * 1024 * 1024 - 100) + key)
        with self.assertRaisesRegex(ValueError, 'Private key material'):
            self.prepare()
        self.assertFalse(self.output.exists())

    def test_utf16_private_key_with_different_format_is_rejected(self):
        key = Path(self.args.private_key).read_text('utf-8').replace('><', '>\n<')
        self.write('presets/renamed-data.xml', key.encode('utf-16'))
        with self.assertRaisesRegex(ValueError, 'Private key material'):
            self.prepare()
        self.assertFalse(self.output.exists())

    def test_private_key_cannot_live_inside_source(self):
        target = self.source / 'not-for-release/private.xml'
        target.parent.mkdir()
        shutil.copyfile(self.args.private_key, target)
        self.args.private_key = str(target)
        with self.assertRaisesRegex(ValueError, 'separate locations'):
            self.prepare()

    def test_existing_release_is_preserved(self):
        self.output.mkdir()
        old = self.output / 'keep.bin'
        old.write_bytes(b'existing release')
        with self.assertRaisesRegex(ValueError, 'already exists'):
            self.prepare()
        self.assertEqual(old.read_bytes(), b'existing release')

    def test_source_is_unchanged_and_same_assets_are_deterministic(self):
        before = {path.relative_to(self.source).as_posix(): path.read_bytes() for path in self.source.rglob('*') if path.is_file()}
        self.prepare()
        first = {path.name: path.read_bytes() for path in self.output.iterdir()}
        self.args.output = str(self.folder / 'release-again')
        self.prepare()
        second = {path.name: path.read_bytes() for path in Path(self.args.output).iterdir()}
        self.assertEqual(first, second)
        self.assertEqual(before, {path.relative_to(self.source).as_posix(): path.read_bytes() for path in self.source.rglob('*') if path.is_file()})

    def test_source_channel_pinned_repository_must_match(self):
        path = self.source / 'updates/channel.json'
        channel = json.loads(path.read_text('utf-8'))
        channel['repository'] = 'somebody-else/other'
        path.write_text(json.dumps(channel), encoding='utf-8')
        with self.assertRaisesRegex(ValueError, 'different GitHub repository'):
            self.prepare()

    def test_cli_validation_has_no_shell_or_network_side_effects(self):
        for value in ['https://github.com/owner/repo', 'owner/repo.git', 'owner/repo;exit']:
            self.args.repository = value
            with self.assertRaisesRegex(ValueError, 'owner/repo'):
                self.prepare()
        self.args.repository = 'fixture-owner/ai-fill'
        self.args.tag = 'v0.3.59/../../escape'
        with self.assertRaisesRegex(ValueError, 'release tag'):
            self.prepare()
        result = subprocess.run([sys.executable, str(ROOT / 'scripts/prepare_update.py'), '--help'], capture_output=True)
        self.assertEqual(result.returncode, 0)
        self.assertIn(b'--private-key', result.stdout)

    def test_windows_unsafe_paths_are_rejected_before_packaging(self):
        for name in ['../escape', 'web/CON.js', 'web/a:ads', 'web/trailing.', '/absolute', 'web/a\\b']:
            with self.assertRaisesRegex(ValueError, 'Unsafe release path'):
                release.valid_relative(name)

    def test_manifest_exceeding_client_download_limit_is_rejected(self):
        # A short fixture root keeps ordinary Windows path lengths valid while
        # creating enough legitimate long asset names to exceed 1 MiB of JSON.
        short_source = self.artifacts / 'manifest-limit-source'
        self.source.rename(short_source)
        self.source = short_source
        self.args.source = str(short_source)
        for index in range(6500):
            self.write('web/' + 'a' * 90 + str(index).zfill(4) + '.bin', b'fixture')
        with self.assertRaisesRegex(ValueError, '1 MiB client download limit'):
            self.prepare()
        self.assertFalse(self.output.exists())


if __name__ == '__main__':
    suite = unittest.defaultTestLoader.loadTestsFromTestCase(ReleasePreparationTests)
    result = unittest.TextTestRunner(verbosity=2).run(suite)
    if hasattr(ReleasePreparationTests, 'artifacts'):
        (ReleasePreparationTests.artifacts / 'report.json').write_text(json.dumps({
            'tests': result.testsRun, 'failures': len(result.failures),
            'errors': len(result.errors), 'successful': result.wasSuccessful(),
            'network': False, 'photoshop': False, 'productionKeyUsed': False,
        }, indent=2) + '\n', encoding='utf-8')
        print('Offline release test artifacts:', ReleasePreparationTests.artifacts)
    raise SystemExit(not result.wasSuccessful())
