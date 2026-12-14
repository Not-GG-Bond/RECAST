"""Compare source, provider RGB, and Photoshop return at the document's 100% zoom."""
import json
import statistics
import sys
from pathlib import Path
from PIL import Image,ImageDraw,ImageFont,ImageStat

def compare(folder):
    source=Image.open(folder/'source.png').convert('RGB')
    plan=json.loads((folder/'plan.json').read_text())
    raw=Image.open(folder/'raw.png').convert('RGB')
    px=raw.width/plan['paddedWidth']
    py=raw.height/plan['paddedHeight']
    x,y=plan['left']*px,plan['top']*py
    raw=raw.resize(source.size,Image.Resampling.LANCZOS,
                   box=(x,y,x+source.width*px,min(raw.height,y+source.height*py)))
    bounds=json.loads((folder/'meta.json').read_text())['bounds']
    returned=Image.open(folder/'photoshop.png').convert('RGB').crop(bounds)
    assert source.size==returned.size
    patches=[('灰墙',(235,170,315,250)),('木柜',(130,530,195,562))]
    stats={}
    for name,area in patches:
        parts=[im.crop(area) for im in (source,raw,returned)]
        means=[tuple(round(x,2) for x in ImageStat.Stat(part).mean) for part in parts]
        stats[name]={'documentBox':[area[0]+bounds[0],area[1]+bounds[1],area[2]+bounds[0],area[3]+bounds[1]],
                     'meanRGB':means,'rawMinusSource':[round(v-u,2) for u,v in zip(means[0],means[1])],
                     'returnMinusSource':[round(v-u,2) for u,v in zip(means[0],means[2])]}
    font=ImageFont.truetype('C:/Windows/Fonts/msyh.ttc',17)
    area=(95,140,510,590)
    sheet=Image.new('RGB',((area[2]-area[0])*3,area[3]-area[1]+44),'#202020')
    d=ImageDraw.Draw(sheet)
    for i,(im,label) in enumerate(zip((source,raw,returned),('原图','模型原始返回 · 对齐到原图像素','Photoshop 回填 · 已校正'))):
        offset=i*(area[2]-area[0])
        d.text((offset+8,10),label,fill='white',font=font)
        sheet.paste(im.crop(area),(offset,44))
    sheet.save(folder/'comparison-100.png')
    (folder/'samples.json').write_text(json.dumps(stats,ensure_ascii=False,indent=2),encoding='utf-8')
    return stats

if __name__=='__main__':
    print(json.dumps(compare(Path(sys.argv[1])),ensure_ascii=False))
