"""Verify RECAST 1.2.8 standalone Plug-ins package with zero external plugin dependencies."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import socket
import struct
import subprocess
import tempfile
import time
import unittest
import urllib.request
import zipfile

import re

def _detect_version():
    if os.environ.get('RECAST_TEST_VERSION'):
        return os.environ['RECAST_TEST_VERSION']
    build_info = Path(__file__).resolve().parent.parent / 'host' / 'BuildInfo.cs'
    m = re.search(r'Version\s*=\s*"([^"]+)"', build_info.read_text('utf-8'))
    return m.group(1) if m else '1.2.11'

VERSION = _detect_version()
RELEASE_ROOT = Path(os.environ.get('RECAST_RELEASE_DIR', str(Path(__file__).resolve().parent.parent / 'dist' / VERSION)))
RECAST_DIR = RELEASE_ROOT / 'RECAST'
ARCHIVE = RELEASE_ROOT / f'RECAST-{VERSION}-Windows-x64.zip'


def pick_free_port():
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        s.bind(('127.0.0.1', 0))
        return s.getsockname()[1]


class Recast128StandaloneTests(unittest.TestCase):
    def test_required_files_present_and_zero_uxp_ccx_artifacts(self):
        self.assertTrue(RECAST_DIR.is_dir(), f'Missing {RECAST_DIR}')
        required = [
            'RECAST.8li',
            'RECAST.exe',
            'RECAST.exe.config',
            'hover_sam.py',
            'Microsoft.Web.WebView2.Core.dll',
            'Microsoft.Web.WebView2.WinForms.dll',
            'WebView2Loader.dll',
            'properties/native.html',
            'properties/native-platform.js',
            'properties/controller.js',
            'properties/panel.js',
            'properties/panel.css',
            'web/index.html',
            'web/app.js',
            'web/interface.js',
            'web/taskbar.css',
            'web/unified-ui.css',
            'presets/user-color.json',
            'presets/stainless/SKILL.md',
            'flowith-runtime/node.exe',
            'flowith-cowork/VERSION',
            'updates/RECAST-Updater.exe',
            'updates/channel.json',
            '使用说明.md',
        ]
        for rel in required:
            self.assertTrue((RECAST_DIR / rel).is_file(), f'Missing required file: {rel}')

        for forbidden in ('RECAST-Properties.ccx', 'AI-Fill-Properties.ccx', 'Install-Properties.cmd', 'AI Fill.8li'):
            self.assertFalse((RECAST_DIR / forbidden).exists(), f'Forbidden external plugin artifact: {forbidden}')
        self.assertEqual(list(RECAST_DIR.glob('*.ccx')), [])

    def test_native_8li_pe_and_pipl_version_128(self):
        plugin = (RECAST_DIR / 'RECAST.8li').read_bytes()
        self.assertEqual(plugin[:2], b'MZ')
        pe_offset = struct.unpack('<I', plugin[0x3c:0x40])[0]
        self.assertEqual(plugin[pe_offset:pe_offset + 6], b'PE\x00\x00\x64\x86')
        self.assertIn(b'AutoPluginMain', plugin)
        self.assertIn(b'"Name": "RECAST..."', plugin)
        self.assertIn(f'"ComponentVersionDotRevNum": {VERSION.split(".")[-1]}'.encode('ascii'), plugin)

    def test_packaged_ui_removes_uxp_install_controls(self):
        html = (RECAST_DIR / 'web' / 'index.html').read_text('utf-8')
        self.assertIn('<title>RECAST</title>', html)
        self.assertIn(f'content="{VERSION}"', html)
        self.assertNotIn('id="panel-setup"', html)
        self.assertNotIn('id="properties-docked-open"', html)

    def test_zip_archive_is_clean_recast_root(self):
        self.assertTrue(ARCHIVE.is_file(), f'Missing archive {ARCHIVE}')
        with zipfile.ZipFile(ARCHIVE) as z:
            names = z.namelist()
            self.assertTrue(names)
            self.assertTrue(all(n.startswith('RECAST/') for n in names))
            self.assertIn('RECAST/RECAST.8li', names)
            self.assertIn('RECAST/RECAST.exe', names)
            self.assertIn('RECAST/properties/native.html', names)
            self.assertFalse(any(n.lower().endswith('.ccx') for n in names))
            self.assertFalse(any(n.endswith('Install-Properties.cmd') for n in names))

    def test_isolated_webview_mode_boots_and_serves_health(self):
        port = pick_free_port()
        temp_dir = Path(tempfile.mkdtemp(prefix='recast-128-webview-test-'))
        try:
            env = {
                **os.environ,
                'RECAST_STARTUP_MODE': 'webview',
                'RECAST_DATA_DIR': str(temp_dir),
                'RECAST_PROPERTIES_PORT': str(port),
            }
            proc = subprocess.Popen([str(RECAST_DIR / 'RECAST.exe')], cwd=str(RECAST_DIR), env=env)
            try:
                health = None
                deadline = time.time() + 20
                while time.time() < deadline:
                    if proc.poll() is not None:
                        break
                    try:
                        with urllib.request.urlopen(f'http://127.0.0.1:{port}/v1/health', timeout=2) as resp:
                            health = json.loads(resp.read().decode('utf-8'))
                            log_path = temp_dir / 'window.log'
                            if log_path.is_file() and 'startup page init received' in log_path.read_text('utf-8', errors='replace'):
                                break
                    except Exception:
                        pass
                    time.sleep(0.3)
                self.assertIsNotNone(health, 'RECAST.exe did not respond to /v1/health')
                self.assertTrue(health.get('ok'))
                self.assertEqual(health.get('product'), 'RECAST')
                self.assertEqual(health.get('version'), VERSION)
                self.assertEqual(health.get('nativePropertiesProtocol'), 1)
                log_text = (temp_dir / 'window.log').read_text('utf-8', errors='replace')
                self.assertIn('startup WebView controller ready', log_text)
                self.assertIn('startup page init received', log_text)
            finally:
                if proc.poll() is None:
                    proc.terminate()
                    try:
                        proc.wait(timeout=5)
                    except subprocess.TimeoutExpired:
                        proc.kill()
        finally:
            shutil.rmtree(temp_dir, ignore_errors=True)


if __name__ == '__main__':
    unittest.main()
