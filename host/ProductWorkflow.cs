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
            ?"任务：去除目标产品，并合理补全原来被产品遮挡的场景。产品可指器具、包装、容器或其它被要求去除的商品，不限定品类。保留人物、手掌、手指、手臂原有动作、位置、数量和形态，不能跟随产品一起删除或扭曲。保留食物、饮品、植物及其它接触主体的位置、体积和外形；不能为了填背景把食物抹掉或移动。只移除产品本体及确实由该产品产生的接触阴影/倒影，补全真实背景透视、纹理与遮挡；不能留下产品轮廓、透明残影或另换一个产品。"
            :"任务：让目标产品的光照、明暗、反射、接触阴影和投影与已有场景自然融合。严格锁定产品本体的固有颜色、色相纯度与品牌 Logo/文字/丝印标识原样保真，不得漂移产品主色、涂改或糊化标识。产品与场景的位置、比例、角度、结构、轮廓、数量和摆放保持不变，不重新构图、不变形、不换材质或重画背景。依据已有场景判断光源方向、软硬和色温，只调整融合所需的产品受光与接触关系；保留真实金属/玻璃/塑料等材质特征，避免无依据整体调色、过曝、光晕或悬浮。";
        return "第一张输入图是唯一编辑底图与画幅基准，其余图片仅是参考。\n"+scope+"\n"+target
            +"\n用户补充要求："+(instruction.Length==0?"无；按本技能边界处理。":instruction)
            +"\n保护规则优先于补充描述；不明确的对象不擅自删除或移动。保持原尺寸比例，只返回一张完整结果，不要拼图、对比图、文字编号或蒙版。";
    }
}
}
