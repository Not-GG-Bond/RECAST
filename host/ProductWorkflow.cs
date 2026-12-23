using System;

namespace PSAICanvas {
// Channel-neutral editing skills. They never select a model, change an account,
// or change the caller's free/credit mode. Each result is an ordinary request.
public sealed class ProductWorkflow {
    public const string Remove="remove-product", Lighting="product-lighting";
    public readonly string Id;
    readonly string instruction;
    public static bool Supports(string id){return id==Remove || id==Lighting;}
    public ProductWorkflow(string id,string instruction){
        if(!Supports(id))throw new ArgumentException("未知产品编辑技能。");
        Id=id;this.instruction=(instruction??"").Trim();
    }
    public string Name {get{return Id==Remove?"去除产品":"产品光影融合";}}
    public int Count(string requested,bool explicitlyChosen){
        int count=GenerationBatch.Count(requested);
        return explicitlyChosen?count:2;
    }
    public string Label(int index){if(index<1 || index>4)throw new ArgumentOutOfRangeException("index");return Name+" · 方案 "+index;}
    public string Prompt(int index,bool global){
        Label(index);
        string scope=global?"在完整底图中识别本次目标产品。":"仅修改本次蒙版允许区域；选区外和内部孔洞是保护区。";
        string target=Id==Remove
            ?"任务：彻底去除目标产品并无痕重建被遮挡的场景。彻底抹除选区/目标产品本体以及该产品产生的接触阴影和倒影，绝不保留产品轮廓、半透明残影，也绝不替换成其他新产品。严格保留人物、手掌、手指、手臂的原有动作和形态，以及食物、饮品、植物和其他接触主体的位置与外形（如原本被产品遮挡，自然补全合理衔接）。依据周围背景、桌面材质、透视、光照与颗粒纹理无缝补齐空白，过渡自然无切边。"
            :"任务：真实物理光影融合（消除贴图感）。先识别背景场景的主光源方向、光线软硬、色温以及周围已有物体的投影方向与深浅；彻底去除产品边缘违和的抠图白边/黑边和原有的平淡棚拍光。依据场景光线重新塑造产品本体的受光亮面、暗部衰减和来自台面/墙面的真实环境漫反射色，并在产品底部与接触面补充扎实自然的接触阴影（AO）以及与场景同向、软硬一致的真实投影。严格保持产品轮廓、位置、比例、材质属性、固有主色以及品牌 Logo/文字丝印清晰不变，不改变背景内容。";
        return "第一张输入图是唯一编辑底图与画幅基准，其余图片仅是参考。\n"+scope+"\n"+target
            +"\n用户补充要求："+(instruction.Length==0?"无；按本技能目标充分执行。":instruction)
            +"\n保持原尺寸比例，直接返回一张完整融合结果，不要拼图、对比图、文字标签或蒙版。";
    }
}
}
