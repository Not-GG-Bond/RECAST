"""Bundle the user-supplied skill and its four single-image prompt templates."""
from pathlib import Path
import hashlib
import json
import re

ROOT = Path(__file__).resolve().parents[1]
source = Path('E:/插件/不锈钢质感优化.md')
raw = source.read_bytes()
text = raw.decode('utf-8-sig')
target = ROOT / 'presets' / 'stainless'
target.mkdir(parents=True, exist_ok=True)
(target / 'SKILL.md').write_bytes(raw)

def template(title):
    section = text.split('### ' + title + '\n', 1)[1]
    value = re.search(r'```text\s*\n(.*?)\n```', section, re.S)[1]
    # Each API request produces ONE distinct direction, never a four-up collage.
    value = re.sub(r'一次固定输出 4 张独立测试图，不拼图、不加编号文字或水印。', '', value)
    value = value.replace('制作 4 张原尺寸质感测试稿', '制作本次指定方向的一张原尺寸质感稿')
    value = value.replace('四张分别使用镜面反射优化、通透去雾优化、自然平衡镜面和高抛光高级镜面；', '')
    value = re.sub(r'(?:一次)?输出 4 张原尺寸独立结果，.*?(?:。|；)', '', value)
    value = value.replace('输出 4 张原尺寸独立结果，分别对应镜面反射优化、通透去雾优化、自然平衡镜面和高抛光高级镜面；', '')
    value = value.replace('四张', '同批方案').replace('4 张', '同批')
    return value.strip()

names = ['镜面反射', '通透去雾', '自然平衡', '高抛光']
definitions = re.findall(r'^\d\. \*\*(.*?)\*\*：(.*)$', text.split('## 四种质感方向\n', 1)[1].split('\n## ', 1)[0], re.M)
assert len(definitions) == 4
definition = dict(id='stainless', name='不锈钢优化', model='seedream-5-pro', sourceSha256=hashlib.sha256(raw).hexdigest(),
                  templates={key: template(title) for key, title in [('normal', '质感测试模板'), ('relight', '重新打光模板'), ('transfer', '直光质感迁移模板')]},
                  variants=[dict(label=names[i], title=title, instruction=instruction) for i, (title, instruction) in enumerate(definitions)])
(target / 'workflow.json').write_text(json.dumps(definition, ensure_ascii=False, indent=2), 'utf-8')
print('Bundled exact user skill and four distinct directions.')
