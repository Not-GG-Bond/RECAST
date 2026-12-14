"""Rebuild the bundled sRGB table using the candidate's actual Photoshop preset."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import random
import shutil
import subprocess
import tempfile

from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parents[1]


def run(folder, output):
    release = ROOT / 'dist/AI-Fill'
    for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll',
                 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
        shutil.copy2(release / name, folder / name)
    shutil.copytree(release / 'presets', folder / 'presets')
    source = folder / 'Bake.cs'
    source.write_text('class Bake { [System.STAThread] static int Main(string[] files) { try {'
                      'foreach(string file in files) PSAICanvas.ColorPreset.ApplyFile(file); return 0;'
                      '} catch(System.Exception e) { System.Console.Error.WriteLine('
                      '"Photoshop preset integration failed: " + e.GetType().FullName + ": " + e.Message);'
                      'return 1; } } }')
    exe = folder / 'Bake.exe'
    compiler = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    subprocess.run([str(compiler), '/nologo', '/platform:x64', '/out:' + str(exe),
                    '/r:' + str(folder / 'PSAIFill.exe'), str(source)], check=True)
    profile = (Path(os.environ['WINDIR']) / 'System32/spool/drivers/color/sRGB Color Space Profile.icm').read_bytes()
    size = (4096, 4096)
    def band(run):
        pattern = b''.join(bytes([v]) * run for v in range(256))
        return Image.frombytes('L', size, pattern * (65536 // run))
    baked = folder / 'table.png'
    Image.merge('RGB', tuple(band(run) for run in (1, 256, 65536))).save(baked, icc_profile=profile)
    pixels = random.Random(42)
    original = Image.new('RGBA', (64, 32))
    alphas = (32, 64, 128, 192, 240, 255)
    original.putdata([(*pixels.randbytes(3), alphas[i % len(alphas)]) for i in range(2048)])
    sample = folder / 'alpha.png'
    original.save(sample, icc_profile=profile)
    subprocess.run([str(exe), str(baked), str(sample)], check=True, timeout=150)
    table = Image.open(baked).convert('RGB')
    shipped = Image.open(release / 'web/user-color-v1.png').convert('RGB')
    dr, dg, db = ImageChops.difference(table, shipped).split()
    changed = sum(ImageChops.lighter(dr, ImageChops.lighter(dg, db)).histogram()[1:])
    native = Image.open(sample).convert('RGBA')
    # The display contribution of a straight RGB error depends on alpha.
    delta = []
    for (r,g,b,alpha), actual in zip(original.getdata(), native.getdata()):
        key = r + 256*g + 65536*b
        expected = table.getpixel((key % 4096, key // 4096))
        delta.extend(abs(x-y) * alpha / 255 for x,y in zip(expected, actual))
    result = dict(tablePixelSha256=hashlib.sha256(table.tobytes()).hexdigest(),
                  mismatchedValues=changed,
                  alphaChanged=sum(ImageChops.difference(native.getchannel('A'), original.getchannel('A')).histogram()[1:]),
                  meanCompositedError=sum(delta)/len(delta), maxCompositedError=max(delta))
    print(json.dumps(result), flush=True)
    if output:
        table.save(output, icc_profile=profile)
    if (changed and not output) or result['alphaChanged'] or max(delta) > 2:
        raise ValueError('Bundled table or semitransparent pixels differ from the Photoshop preset')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, help='Write the regenerated table for review')
    parser.add_argument('--offline', action='store_true', help='Check packaged asset integrity only; never connect to Photoshop or validate preset rendering')
    args = parser.parse_args()
    if args.offline:
        release = ROOT / 'dist/AI-Fill'
        for name in ('web/user-color-v1.png', 'presets/user-color.json'):
            if (ROOT / name).read_bytes() != (release / name).read_bytes():
                raise ValueError('Packaged preset asset differs from source: ' + name)
        definition = json.loads((release / 'presets/user-color.json').read_text('utf-8-sig'))
        assert definition['id'] == 'user-color-20261027-v1' and len(definition['adjustments']) == 3
        for adjustment in definition['adjustments']:
            assert adjustment['objectClass'] and bytes.fromhex(adjustment['descriptorHex'])
        with Image.open(release / 'web/user-color-v1.png') as table:
            table.load()
            assert table.size == (4096, 4096) and table.mode == 'RGB' and table.info.get('icc_profile')
        print('PASS: packaged LUT and preset match source; complete RGB table, ICC and three descriptors present.')
        print('PENDING: Photoshop-rendered preset equivalence. Offline integrity does not validate preset color output.')
        raise SystemExit(0)
    with tempfile.TemporaryDirectory(prefix='color-table-', dir=ROOT / 'test-results') as temp:
        run(Path(temp), args.output)
