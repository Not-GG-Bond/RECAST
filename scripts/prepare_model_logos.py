"""Bundle fixed, locally rendered SVG brand marks; no runtime network access."""
from pathlib import Path
from urllib.parse import quote
import json
import urllib.request
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[1]
VENDOR=ROOT/'web/vendor/model-logos'
VENDOR.mkdir(parents=True,exist_ok=True)
BASE='https://raw.githubusercontent.com/lobehub/lobe-icons/master/'
NAMES={'gemini':'gemini-color.svg','openai':'openai.svg','jimeng':'jimeng-color.svg'}
def read(path):
    with urllib.request.urlopen(BASE+path,timeout=30) as response:return response.read().decode('utf-8')
license=read('LICENSE')
(VENDOR/'LICENSE.txt').write_text(license,'utf-8')
assets={}
for brand,name in NAMES.items():
    source=read('packages/static-svg/icons/'+name)
    tree=ET.fromstring(source)
    allowed={'svg','title','path','g','defs','linearGradient','radialGradient','stop','clipPath','rect'}
    for node in tree.iter():
        assert node.tag.split('}')[-1] in allowed, node.tag
        for key,value in node.attrib.items():
            assert not key.lower().startswith('on') and not key.endswith('href'),key
            assert 'url(' not in value or value.startswith('url(#'),value
    (VENDOR/name).write_text(source,'utf-8')
    # Background SVG uses a fixed color because it has no parent text context.
    assets[brand]=source.replace('currentColor','#f4f7fd')
def uri(svg):return 'url("data:image/svg+xml,'+quote(svg,safe='')+'")'
css='/* Brand SVGs: LobeHub lobe-icons, MIT; see vendor/model-logos/LICENSE.txt. */\n'
css+=':root{'+''.join('--model-logo-'+brand+':'+uri(svg)+';' for brand,svg in assets.items())+'}\n'
css+=':root[data-theme=light]{--model-logo-openai:'+uri(assets['openai'].replace('#f4f7fd','#243145'))+'}\n'
custom='<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="#8996a9" stroke-width="1.6" stroke-linecap="round"><rect x="4" y="4" width="16" height="16" rx="5"/><path d="M8 9h8M8 15h8M10 7v4M14 13v4"/></svg>'
css+=':root{--model-logo-custom:'+uri(custom)+'}\n'
for brand in [*assets,'custom']:css+='[data-model-brand='+brand+']{--model-logo:var(--model-logo-'+brand+')}\n'
css+='''.model-logo{display:block;flex:0 0 20px;width:20px;height:20px;background:var(--model-logo) center/18px 18px no-repeat;pointer-events:none}
select.liquid-select[data-model-brand]{background-image:var(--model-logo),url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 12 12'%3E%3Cpath d='m3 4.5 3 3 3-3' fill='none' stroke='%239ca8b8' stroke-width='1.5' stroke-linecap='round' stroke-linejoin='round'/%3E%3C/svg%3E")!important;background-size:18px 18px,12px 12px!important;background-position:left 9px center,right 9px center!important;background-repeat:no-repeat!important;padding-left:33px!important}
.composer-model::before{content:none}
.liquid-select-option:has(.model-logo){gap:10px}
.liquid-select-label{flex:1;overflow:hidden;text-overflow:ellipsis;min-width:0}
.liquid-select-option[aria-selected=true]>.liquid-select-label{font-weight:600}
'''
(ROOT/'web/model-logos.css').write_text(css,'utf-8')
(VENDOR/'SOURCES.json').write_text(json.dumps({brand:BASE+'packages/static-svg/icons/'+name for brand,name in NAMES.items()},indent=2),'utf-8')
print('Bundled Gemini, OpenAI and Jimeng vector marks and license.')
