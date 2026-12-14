"""Read-only saved-image diagnosis. Does not contact Photoshop or a provider."""
from pathlib import Path
import hashlib
import json
import math
from statistics import median
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results/nonactive-design-0151'
OUT.mkdir(parents=True, exist_ok=True)
cache = Path('D:/PS生成插件缓存文件')
patch_path = cache / '20261209-181855-acf51c8d.png'
source_path = cache / '.ai-fill-previews/2e4a53f9ab464efea8667c9b3f32f4cf-base.png'
rows = json.loads(Path.home()/Path('AppData/Local/PSAIFill/results.json').read_text('utf-8-sig'))
if not isinstance(rows, list):
    rows = rows.get('items', rows.get('results', []))
row = next(x for x in rows if x.get('File') == patch_path.name)
meta = row['Meta']
source = Image.open(source_path).convert('RGBA')
patch = Image.open(patch_path).convert('RGBA')
sx, sy = source.width / meta['docWidth'], source.height / meta['docHeight']
left, top, right, bottom = meta.get('placementBounds', meta['bounds'])
rect = tuple(round(v * scale) for v, scale in zip((left, top, right, bottom), (sx, sy, sx, sy)))
returned = patch.resize((rect[2] - rect[0], rect[3] - rect[1]), Image.Resampling.LANCZOS)
composite = source.copy()
composite.alpha_composite(returned, (rect[0], rect[1]))

# Interpret the saved registration on its actual analysis grid; this is a
# bound on affine coordinate displacement, not an estimate of model warping.
correction = meta['correction']
m = correction['transform']
aw, ah = correction['analysisWidth'], correction['analysisHeight']
corners = [(0, 0), (aw, 0), (0, ah), (aw, ah)]
delta = [((m['a'] * x + m['c'] * y + m['tx'] - x) * (right - left) / aw,
          (m['b'] * x + m['d'] * y + m['ty'] - y) * (bottom - top) / ah) for x, y in corners]
max_affine_x = max(abs(x) for x, _ in delta)
max_affine_y = max(abs(y) for _, y in delta)

# A reproducible visual aid for this wooden background ONLY. The first brown
# run is not a semantic object detector or a proposed production seam fix.
def brown(pixel):
    r, g, b, a = pixel
    return a > 250 and r > 75 and r - b >= 25 and r - g >= 4

def first_run(image, x):
    run = 0
    for y in range(0, min(420, image.height)):
        run = run + 1 if brown(image.getpixel((x, y))) else 0
        if run == 5:
            return y - 4
    return None

neighbor_x = list(range(rect[0] - 24, rect[0] - 4)) + list(range(rect[2] + 4, rect[2] + 24))
neighbor_tops = [v for x in neighbor_x if 0 <= x < source.width and (v := first_run(source, x)) is not None]
neighbor_top = median(neighbor_tops)
opaque_tops = []
for x in range(rect[0], rect[2]):
    y = first_run(composite, x)
    if y is not None and rect[1] <= y < rect[3] and returned.getpixel((x - rect[0], y - rect[1]))[3] > 250:
        opaque_tops.append(y)
assert neighbor_tops and opaque_tops
opaque_tops.sort()
early_top = opaque_tops[len(opaque_tops) // 10]
observed_height_doc = (neighbor_top - early_top) / sy

crop = (max(0, rect[0] - 100), 80, min(source.width, rect[2] + 100), 400)
w, h = crop[2] - crop[0], crop[3] - crop[1]
contact = Image.new('RGB', (w * 2, h + 30), '#eeeeee')
draw = ImageDraw.Draw(contact)
for i, (im, label) in enumerate(((source, 'Saved source preview'), (composite, 'Saved patch at recorded document bounds'))):
    contact.paste(im.crop(crop).convert('RGB'), (i * w, 30))
    draw.text((i * w + 8, 8), label, fill='black')
contact.save(OUT / 'saved-seam-source-vs-patch.png')
result = {
    'readOnly': True, 'photoshopCalled': False, 'generated': False,
    'assets': {patch_path.name: hashlib.sha256(patch_path.read_bytes()).hexdigest(),
               source_path.name: hashlib.sha256(source_path.read_bytes()).hexdigest()},
    'documentDimensions': [meta['docWidth'], meta['docHeight']], 'bounds': [left, top, right, bottom],
    'previewDimensions': list(source.size), 'patchDimensions': list(patch.size),
    'maximumSavedAffineDisplacementDocumentPixels': {'x': max_affine_x, 'y': max_affine_y},
    'woodTopHeuristic': {'neighborMedianPreviewY': neighbor_top, 'opaquePatchTenthPercentilePreviewY': early_top,
                         'heightDifferenceDocumentPixels': observed_height_doc, 'notSemanticDetector': True},
    'rawModelImageAvailable': False,
    'conclusion': 'Recorded affine translation/scale alone cannot explain the tall wooden protrusion. Saved patch already differs structurally; raw unavailable, so model vs earlier composition remains unassigned.',
    'fixed': False,
}
(OUT / 'saved-seam-analysis.json').write_text(json.dumps(result, ensure_ascii=False, indent=2), 'utf-8')
print(json.dumps(result, ensure_ascii=False, indent=2))
