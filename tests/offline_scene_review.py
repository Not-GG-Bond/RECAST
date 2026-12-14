"""Replay saved real provider responses without PS, credentials or clipboard access.

These are independent recorded-input cases, not a newly generated or Photoshop
returned multi-round chain. Actual placement and client acceptance stay separate.
"""
import hashlib
import json
import shutil
import subprocess
import uuid
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFont, ImageStat

ROOT = Path(__file__).resolve().parents[1]
CSC = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'


def mean(image, box):
    return [round(x, 3) for x in ImageStat.Stat(image.crop(box)).mean[:3]]


def inspect(case, local):
    source = Image.open(case / 'source.png').convert('RGBA')
    mask = Image.open(case / 'mask.png').convert('RGBA').getchannel('A')
    prepared = Image.open(case / 'return-mask.png').convert('RGBA').getchannel('A')
    correction = json.loads((case / 'correction.json').read_text('utf-8'))[0]
    patch = Image.open(case / 'patch.png').convert('RGBA')
    result = {'scope': 'offline-recorded-response', 'rawSha256': hashlib.sha256((case / 'raw.png').read_bytes()).hexdigest(),
              'patchSize': patch.size, 'correction': correction}
    if not local:
        # Outpainting has a deliberately different overlap mask and edge bleed.
        # This replay checks composition completes, not scene continuity quality.
        return result
    result['authoredMaskUnchanged'] = ImageChops.difference(mask, prepared).getbbox() is None
    assert result['authoredMaskUnchanged'], 'Return mask changed the authored selection: ' + str(case)
    values = set(prepared.tobytes())
    if values <= {0, 255}:
        result['nativeAlphaHard'] = set(patch.getchannel('A').tobytes()) <= {0, 255}
        assert result['nativeAlphaHard'], 'Hard selection gained a feathered output rim'
    # Simulate document-sized compositing only. This does not invoke Photoshop.
    resized = patch.resize(source.size, Image.Resampling.LANCZOS)
    returned = Image.alpha_composite(source, resized).convert('RGB')
    returned.save(case / 'offline-composite.png')
    plan = json.loads((case / 'plan.json').read_text('utf-8'))
    raw = Image.open(case / 'raw.png').convert('RGB')
    px, py = raw.width / plan['paddedWidth'], raw.height / plan['paddedHeight']
    x, y = plan['left'] * px, plan['top'] * py
    raw = raw.resize(source.size, Image.Resampling.LANCZOS, box=(x, y, x + source.width * px, min(raw.height, y + source.height * py)))
    original = source.convert('RGB')
    result['samples'] = {}
    for name, box in [('gray-wall', (235, 170, 315, 250)), ('cabinet', (130, 530, 195, 562))]:
        values = [mean(im, box) for im in (original, raw, returned)]
        raw_error = [round(b-a, 3) for a, b in zip(values[0], values[1])]
        final_error = [round(b-a, 3) for a, b in zip(values[0], values[2])]
        result['samples'][name] = {'box': box, 'meanRGB': values, 'rawMinusSource': raw_error, 'offlineMinusSource': final_error}
        # Unchanged background probes retain the reviewed half-level tolerance.
        # This still is a Pillow simulation, not Photoshop placement acceptance.
        assert max(map(abs, final_error)) <= .5, result['samples'][name]
    area = (95, 140, 510, 590)
    width, height = area[2]-area[0], area[3]-area[1]
    sheet = Image.new('RGB', (3*width, height+44), '#202020')
    draw = ImageDraw.Draw(sheet)
    font = ImageFont.truetype('C:/Windows/Fonts/msyh.ttc', 16)
    for i, (image, label) in enumerate(zip((original, raw, returned), ('原图', '模型原始返回', '新版离线合成 · 非 PS 回填'))):
        sheet.paste(image.crop(area), (i*width, 44))
        draw.text((i*width+8, 10), label, font=font, fill='white')
    sheet.save(case / 'offline-comparison-100.png')
    return result


def run():
    output = ROOT / 'test-results' / ('offline-scenes-' + uuid.uuid4().hex[:8])
    output.mkdir()
    runtime = ROOT / 'dist/AI-Fill'
    refs = ['System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Web.Extensions.dll', 'System.Security.dll', 'System.Net.Http.dll']
    for name in ['PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll']:
        shutil.copy2(runtime / name, output / name)
        if name != 'WebView2Loader.dll':
            refs.append(str(output / name))
    subprocess.run([CSC, '/nologo', '/platform:x64', '/out:' + str(output/'Scene.exe'), *['/r:'+r for r in refs], str(ROOT/'tests/LiveSelectionSeamTests.cs')], check=True)
    fixtures = [(ROOT/'test-results/0392'/name, False) for name in ('window', 'tiles')]
    fixtures += [(ROOT/'test-results/scene-chain-bb8bca42'/f'round-{i}', True) for i in range(1, 4)]
    records = {'scope': 'offline-only', 'photoshopAccess': False, 'systemClipboardAccess': False,
               'paidRequests': False, 'cases': {}}
    print(output, flush=True)
    for fixture, local in fixtures:
        case = output / fixture.name
        case.mkdir()
        for name in ('meta.json', 'plan.json', 'source.png', 'mask.png', 'raw.png', 'preview.png'):
            if name == 'preview.png' and not (fixture/name).exists():
                continue
            shutil.copy2(fixture/name, case/name)
        subprocess.run([str(output/'Scene.exe'), str(ROOT), str(case), '--offline'], check=True, timeout=180)
        records['cases'][fixture.name] = inspect(case, local)
        (output/'replay.json').write_text(json.dumps(records, ensure_ascii=False, indent=2), 'utf-8')
        print('PASS:', fixture.name, json.dumps(records['cases'][fixture.name].get('samples', 'composition-only'), ensure_ascii=False), flush=True)
    print('No Photoshop, shared clipboard, live settings or API access performed.', flush=True)


if __name__ == '__main__':
    run()
