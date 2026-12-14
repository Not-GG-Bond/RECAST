"""Create fixed-viewport review pairs. No product/installation writes."""
from pathlib import Path
from PIL import Image,ImageDraw,ImageFont

ROOT=Path(__file__).resolve().parents[1]
WEB=ROOT/'build/direction-r1/app/web'
SHOTS=ROOT/'build/direction-r1/app/test-results/ios-preview'
OLD=ROOT/'build/ios27-review/app/test-results/ios-preview'
font=ImageFont.truetype('C:/Windows/Fonts/msyh.ttc',15)
for a,b,name in [('real-model-grouped.png','model-expanded-light.png','model'),('settings-connections.png','settings-overview.png','settings'),('chat-light.png','chat-light.png','chat')]:
    old,new=Image.open(OLD/a).convert('RGB'),Image.open(SHOTS/b).convert('RGB')
    # Frames are not stretched. Center each at its original pixel dimensions.
    w,h=max(old.width,new.width),max(old.height,new.height)
    out=Image.new('RGB',(w*2+20,h+44),'#e8e8eb');d=ImageDraw.Draw(out)
    d.text((16,11),'0.3.108 · 已退回',font=font,fill='#333333');d.text((w+36,11),'新方向 R1 · 隔离预览',font=font,fill='#333333')
    out.paste(old,((w-old.width)//2,44));out.paste(new,(w+20+(w-new.width)//2,44))
    out.save(WEB/'assets'/('comparison-'+name+'.png'))
print('Fixed-scale comparison images:',WEB/'assets')
