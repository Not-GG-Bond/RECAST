"""Bundle the user's exact food skill and portable repair prompt sections."""
from pathlib import Path
import hashlib
import json
import re

ROOT = Path(__file__).resolve().parents[1]
source = Path('E:/插件/4K-食材精修-V2.md')
raw = source.read_bytes()
text = raw.decode('utf-8-sig').replace('\r\n', '\n')
target = ROOT / 'presets' / 'food'
target.mkdir(parents=True, exist_ok=True)
(target / 'SKILL.md').write_bytes(raw)


def section(title):
    match = re.search(r'^## ' + re.escape(title) + r'\s*\n(.*?)(?=^## |\Z)', text, re.M | re.S)
    if not match:
        raise ValueError('Missing skill section: ' + title)
    return match[1].strip()


def template(title):
    match = re.search(r'^### ' + re.escape(title) + r'\s*\n```text\s*\n(.*?)\n```', text, re.M | re.S)
    if not match:
        raise ValueError('Missing skill template: ' + title)
    return match[1].strip()


definition = {
    'id': 'food',
    'name': '食材精修',
    'model': 'gemini-nano-banana-2.1',
    'sourceSha256': hashlib.sha256(raw).hexdigest(),
    'templates': {
        'fidelity': template('保真修复模板'),
        'naturalize': template('食材自然化模板'),
    },
    'rules': '\n\n'.join(section(name) for name in ('核心目标', '解剖与质感标准', '烹饪物理规则', '全局约束')),
    'superResolution': {
        'requiredCapability': 'non-semantic-image-super-resolution',
        'preferredLongEdge': 3840,
        'generation4KIsNotSuperResolution': True,
    },
}
(target / 'workflow.json').write_text(json.dumps(definition, ensure_ascii=False, indent=2), encoding='utf-8')
print('Bundled exact food skill and two repair templates; no super-resolution endpoint inferred.')
