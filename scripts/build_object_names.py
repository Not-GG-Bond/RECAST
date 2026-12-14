"""Build the offline object dictionary from local CLIP assets. No network access."""
import hashlib, json, sys
from pathlib import Path
import numpy as np
import onnxruntime as ort

# Keep classes visually distinct. Unknown / low-confidence crops must abstain.
classes = '''
奶瓶 baby bottle
奶瓶 baby feeding bottle with a nipple
奶瓶 baby milk bottle with a cap
奶瓶 baby bottle with a lid
奶瓶 baby feeding bottle with a santa hat
学饮杯 toddler straw cup
包装袋 bag of baby wipes
圣诞树 christmas tree with lights
学饮杯 baby sippy cup with two handles
学饮杯 sippy cup
礼盒 gift box
礼盒 wrapped gift box with a bow
礼盒 christmas present wrapped with ribbon
蝴蝶结 ribbon bow
小熊 teddy bear
毛绒玩具 stuffed animal toy
圣诞老人 santa claus
圣诞帽 santa hat
圣诞树 decorated christmas tree
装饰球 christmas ornament ball
水晶球 snow globe
雪人 snowman
灯串 string lights
壁炉 fireplace with fire
窗帘 curtains
门 door
门把手 door handle
窗户 window
文字 a chinese character
文字 printed chinese text
文字 lettering and typography
标志 brand logo
包装袋 product packaging pouch
纸盒 cardboard packaging box
罐子 jar
饮料罐 soda can
瓶子 bottle
饮料瓶 plastic beverage bottle
玻璃杯 clear glass tumbler
保温杯 insulated travel mug
马克杯 ceramic mug
茶杯 teacup
水壶 kettle
茶壶 teapot
酒杯 wine glass
碗 bowl
盘子 plate
筷子 pair of chopsticks
筷子 chopsticks held in hand
勺子 spoon
叉子 fork
锅 frying pan
锅 cooking pot
餐桌 dining table
桌布 tablecloth
餐垫 placemat
虾 cooked shrimp
鱼 fish
葡萄 bunch of grapes
苹果 apple fruit
草莓 strawberry
橙子 orange fruit
柠檬 lemon
绿叶菜 leafy vegetables
米饭 cooked rice
面条 noodles
肉 meat
菜品 food dish
面包 bread
蛋糕 cake
人物 person
手 human hand and fingers
手臂 arm
脸 human face
头发 hair
眼镜 eyeglasses
帽子 hat
上衣 shirt
裤子 trousers
裙子 dress
鞋 shoes
包 handbag
手表 wristwatch
项链 necklace
戒指 ring jewelry
口红 lipstick
化妆品 cosmetics
香水瓶 perfume bottle
耳机 headphones
手机 smartphone
电脑 laptop computer
键盘 keyboard
相机 camera
汽车 car
自行车 bicycle
猫 cat
狗 dog
鸟 bird
花 flowers
植物 plant
树 tree
沙发 sofa
靠垫 pillow
椅子 chair
地毯 carpet rug
灯 lamp
建筑 building
天空 sky
雪 snow
背景 background scenery
背景 blurred background
背景 wall
背景 floor
'''

def build(root):
    def checked(file,digest):
        path=root/file
        if hashlib.sha256(path.read_bytes()).hexdigest()!=digest: raise ValueError(file)
        return path
    model=json.loads(checked('tokenizer.json','f7f3b7af117d467b58374797691a6438d3e6b9e9cef800dfd5dced7f697a90cd').read_text('utf8'))['model']
    merges={tuple(m.split()):i for i,m in enumerate(model['merges'])}
    def tokens(word):
        seq=list(word); seq[-1]+='</w>'
        while len(seq)>1:
            rank,p=min((merges.get((seq[i],seq[i+1]),10**8),i) for i in range(len(seq)-1))
            if rank==10**8: break
            seq[p:p+2]=[seq[p]+seq[p+1]]
        return [model['vocab'][s] for s in seq]
    session=ort.InferenceSession(str(checked('text_model_quantized.onnx','73baab855d406190da9faa498cfedf65f15cf309f4cc7385b7b032e6d08e5c3a')),providers=['CPUExecutionProvider'])
    prompts=['a photo of {} .','a close up photo of {} .','a cropped image of {} .']
    labels,english=zip(*(row.split(' ',1) for row in classes.strip().splitlines()))
    ids=[[49406]+[i for word in p.format(e).split() for i in tokens(word)]+[49407] for e in english for p in prompts]
    x=np.full((len(ids),max(map(len,ids))),49407,np.int64)
    for i,line in enumerate(ids): x[i,:len(line)]=line
    y=np.concatenate([session.run(None,{'input_ids':x[i:i+12]})[0] for i in range(0,len(ids),12)])
    def unit(a):return a/np.linalg.norm(a,axis=-1,keepdims=True)
    vectors=unit(unit(y).reshape(len(labels),len(prompts),512).mean(axis=1))
    np.savez(root/'names.npz',vectors=vectors,labels=np.array(labels))

if __name__=='__main__':build(Path(sys.argv[1]))

