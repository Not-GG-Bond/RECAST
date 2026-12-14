"""Synthetic runtime fixtures only. No runtime, browser, or Photoshop is run."""
from pathlib import Path
import importlib.util
import json
import struct
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('runtime_package', ROOT/'scripts/webview_runtime_package.py')
runtime = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runtime)


class RuntimePackaging(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='ai-fill-runtime-fixture-')
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.source = self.root/'微软 固定运行时'
        self.source.mkdir()
        pe = bytearray(134)
        pe[:2] = b'MZ'
        pe[0x3c:0x40] = struct.pack('<I', 128)
        pe[128:134] = b'PE\0\0\x64\x86'
        for name in ('msedgewebview2.exe', 'msedge.dll'):
            (self.source/name).write_bytes(pe)
        for name in ('icudtl.dat', 'resources.pak', 'locales/zh-CN.pak'):
            path = self.source/name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b'synthetic fixture, not a browser')
        self.license = self.root/'runtime-license-fixture.txt'
        self.license.write_text('Synthetic test license; not Microsoft redistribution approval.')
        self.out = self.root/'只读路径模拟 中文 空格'/'AI Fill'

    def test_copied_bytes_and_inventory_match(self):
        prepared = runtime.prepare(self.source, self.license)
        manifest = runtime.package(prepared, self.out)
        self.assertEqual(manifest['files'], runtime.inventory(self.out/'WebView2Runtime'))
        self.assertEqual(manifest, json.loads((self.out/'webview-runtime-components.json').read_text('utf-8')))
        self.assertNotIn(str(self.source), json.dumps(manifest))
        self.assertEqual(self.license.read_bytes(), (self.out/'WebView2-Runtime-LICENSE.txt').read_bytes())

    def test_loader_without_browser_is_rejected(self):
        (self.source/'msedgewebview2.exe').unlink()
        with self.assertRaisesRegex(ValueError, 'incomplete'):
            runtime.prepare(self.source, self.license)
        self.assertFalse(self.out.exists())

    def test_missing_resource_is_rejected(self):
        (self.source/'resources.pak').unlink()
        with self.assertRaisesRegex(ValueError, 'incomplete'):
            runtime.prepare(self.source, self.license)

    def test_wrong_architecture_is_rejected(self):
        path = self.source/'msedge.dll'
        pe = bytearray(path.read_bytes()); pe[132:134] = b'\x4c\x01'; path.write_bytes(pe)
        with self.assertRaisesRegex(ValueError, 'x64'):
            runtime.prepare(self.source, self.license)

    def test_writable_profile_never_enters_release(self):
        path = self.source/'User Data'/'Default'; path.mkdir(parents=True)
        (path/'Preferences').write_text('{}')
        with self.assertRaisesRegex(ValueError, 'profile data'):
            runtime.prepare(self.source, self.license)
        self.assertFalse(self.out.exists())

    def test_license_is_required(self):
        self.license.write_bytes(b'')
        with self.assertRaisesRegex(ValueError, 'license'):
            runtime.prepare(self.source, self.license)

    def test_official_interop_dlls_remain_byte_identical(self):
        for arch in ('x64', 'x86'):
            path = self.source/'EBWebView'/arch/'EmbeddedBrowserWebView.dll'
            path.parent.mkdir(parents=True)
            path.write_bytes(b'synthetic release assembly ' + arch.encode())
        manifest = runtime.package(runtime.prepare(self.source, self.license), self.out)
        for arch in ('x64', 'x86'):
            name = 'EBWebView/' + arch + '/EmbeddedBrowserWebView.dll'
            self.assertIn(name, manifest['files'])
            self.assertEqual((self.source/name).read_bytes(), (self.out/'WebView2Runtime'/name).read_bytes())

    def test_official_capitalized_locales_is_preserved(self):
        (self.source/'locales').rename(self.source/'locale-temp')
        (self.source/'locale-temp').rename(self.source/'Locales')
        manifest = runtime.package(runtime.prepare(self.source, self.license), self.out)
        self.assertIn('Locales/zh-CN.pak', manifest['files'])
        self.assertEqual((self.source/'Locales/zh-CN.pak').read_bytes(), (self.out/'WebView2Runtime/Locales/zh-CN.pak').read_bytes())

    def test_ebwebview_unknown_files_and_profiles_remain_rejected(self):
        for name in ('Default/Preferences', 'Cache/data', 'Crashpad/report', 'x64/Preferences', 'Profile 2/Preferences', 'Unknown/data'):
            with self.subTest(name=name):
                path = self.source/'EBWebView'/name
                path.parent.mkdir(parents=True)
                path.write_text('not a release file')
                with self.assertRaisesRegex(ValueError, 'profile data'):
                    runtime.prepare(self.source, self.license)
                import shutil
                shutil.rmtree(self.source/'EBWebView')

    def test_changed_source_prevents_copy(self):
        prepared = runtime.prepare(self.source, self.license)
        (self.source/'resources.pak').write_bytes(b'different bytes')
        with self.assertRaisesRegex(ValueError, 'changed after preflight'):
            runtime.package(prepared, self.out)
        self.assertFalse(self.out.exists())

    def test_cannot_merge_different_runtime_versions(self):
        runtime.package(runtime.prepare(self.source, self.license), self.out)
        (self.source/'resources.pak').write_bytes(b'a new runtime version')
        with self.assertRaisesRegex(ValueError, 'Different runtime bytes'):
            runtime.package(runtime.prepare(self.source, self.license), self.out)
        self.assertNotEqual(runtime.inventory(self.source), runtime.inventory(self.out/'WebView2Runtime'))

    def test_rebuilding_identical_bytes_is_allowed(self):
        prepared = runtime.prepare(self.source, self.license)
        first = runtime.package(prepared, self.out)
        second = runtime.package(prepared, self.out)
        self.assertEqual(first, second)

    def test_source_cannot_be_release_output(self):
        with self.assertRaisesRegex(ValueError, 'independent directories'):
            runtime.package(runtime.prepare(self.source, self.license), self.source/'release')
        self.assertFalse((self.source/'release').exists())

    def test_old_signed_update_cannot_silently_drop_runtime(self):
        spec = importlib.util.spec_from_file_location('prepare_update', ROOT/'scripts/prepare_update.py')
        update = importlib.util.module_from_spec(spec); spec.loader.exec_module(update)
        (self.out/'WebView2Runtime').mkdir(parents=True)
        # No key is opened and no signer/installer/network is invoked.
        with self.assertRaisesRegex(ValueError, 'does not include the bundled'):
            update.source_files(self.out, self.root/'must-not-read-key')


if __name__ == '__main__':
    unittest.main(verbosity=2)
