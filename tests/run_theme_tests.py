"""Run shared theme and native child-window regressions without visible windows.

Build dist/AI-Fill first. Use --native-only to check the packaged host without
opening WebView pages. All profiles stay inside test-results, away from user data.
"""
from pathlib import Path
import argparse
import shutil
import subprocess
import uuid

ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT / 'dist' / 'AI-Fill'
CSC = Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--native-only', action='store_true')
    args = parser.parse_args()
    out = ROOT / 'test-results' / ('theme-regression-' + uuid.uuid4().hex[:8])
    out.mkdir(parents=True)
    for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll',
                 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
        shutil.copy2(DIST / name, out / name)
    refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll',
            'System.Windows.Forms.dll', 'System.Web.Extensions.dll']
    refs += [str(out / name) for name in ('PSAIFill.exe',
             'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll')]
    names = ['ChildThemeTests', 'TaskbarRestTimingTests']
    if not args.native_only:
        names += ['SharedThemeVisualTests', 'InterfaceVisualTests']
    for name in names:
        exe = out / (name + '.exe')
        subprocess.run([str(CSC), '/nologo', '/platform:x64', '/out:' + str(exe)]
                       + ['/r:' + ref for ref in refs]
                       + [str(ROOT / 'tests' / (name + '.cs'))], check=True)
        target = out if name == 'ChildThemeTests' else ROOT
        result = subprocess.run([str(exe), str(target)], capture_output=True,
                                timeout=120 if name == 'InterfaceVisualTests' else 45)
        log = result.stdout + result.stderr
        (out / (name + '.log')).write_bytes(log)
        print(log.decode('utf-8', errors='replace').replace('\r\n', '\n'), end='')
        result.check_returncode()
    print('Theme regression artifacts:', out)


if __name__ == '__main__':
    main()
