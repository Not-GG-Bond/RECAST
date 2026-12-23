using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PSAICanvas {
public sealed class StainlessWorkflow {
    public const string Id="stainless";
    readonly Dictionary<string,object> definition;
    readonly object[] variants;
    readonly string instruction;
    bool highResolution;
    public readonly bool Relight,Transfer,FourK;
    public StainlessWorkflow(string instruction) {
        this.instruction=(instruction??"").Trim();
        definition=Json.Object(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"presets","stainless","workflow.json")));
        variants=Json.Array(definition,"variants");
        if(Json.Str(definition,"id")!=Id || variants.Length!=4)throw new Exception("不锈钢 skill 文件不完整，请重新安装插件。");
        string affirmative=Regex.Replace(this.instruction,@"(?:不要|无需|不必|禁止|不需要|不允许|不用|不|避免)\s*重新打光","");
        Relight=affirmative.Contains("重新打光");
        Transfer=!Relight && Regex.IsMatch(this.instruction,"上面的质感|这种直光|参考图这种光|这个直光|直光效果");
        FourK=Regex.IsMatch(Regex.Replace(this.instruction,@"(?:不要|无需|不必|禁止|不需要|不用|不)\s*4\s*[kK]",""),@"(?i)(?<![a-z0-9])4\s*k(?![a-z0-9])");
    }
    public void Configure(Dictionary<string,object> settings) {
        // Respect the user's current model instead of forcing seedream-5-pro,
        // so Banana 3 / Banana 2.1 / Seedream all work natively with this skill.
        if(FourK || Json.Str(settings,"resolution")=="4K")settings["resolution"]="4K";
        else if(string.IsNullOrEmpty(Json.Str(settings,"resolution")))settings["resolution"]="auto";
        highResolution=Json.Str(settings,"resolution")=="4K";
        if(Json.Str(settings,"imageModel")=="seedream-5-pro"){
            var extra=Json.Object(Json.Str(settings,"extra","{}"));
            foreach(string name in new[]{"size","n","sequential_image_generation","sequential_image_generation_options","response_format"})extra.Remove(name);
            extra["sequential_image_generation"]="disabled";settings["extra"]=Json.Encode(extra);
        }
        // Fixed skill rules bypass general prompt rewriting.
        settings["refine"]=false;settings["sendMask"]=true;
    }
    public void ConfigureDreamina(Dictionary<string,object> snapshot,DesignFlowState state) {
        if(state==null || !state.available)throw new Exception(state==null?"请先连接 DesignFlow 的即梦渠道。":state.message);
        object providerValue;
        var provider=state.providers.TryGetValue("dreamina",out providerValue)?providerValue as Dictionary<string,object>:null;
        if(provider==null || !Json.Bool(provider,"connected") || !Json.Bool(provider,"authenticated"))throw new Exception("不锈钢优化需要已连接的即梦账号，请在 DES 中连接即梦。");
        var selected=state.models.FirstOrDefault(m=>m.channel=="dreamina" && m.supported && m.upstreamModel=="seedream_5.0_pro");
        if(selected==null)throw new Exception("即梦目录中暂无可用的 Seedream 5.0 Pro；未切换其他渠道或模型。");
        string currentChannel=Json.Str(snapshot,"generationChannel","api");
        string size=currentChannel=="designflow"?Json.Str(snapshot,"designflowSize"):currentChannel=="flowith"?Json.Str(snapshot,"flowithSize"):Json.Str(snapshot,"resolution");
        snapshot["resolution"]=String.Equals(size,"4K",StringComparison.OrdinalIgnoreCase)?"4K":"2K";
        Configure(snapshot);
        string requested=Json.Str(snapshot,"resolution");
        if(!selected.capabilities.supportedImageSizes.Any(s=>String.Equals(s,requested,StringComparison.OrdinalIgnoreCase)))throw new Exception("即梦技能模型不支持所选的 "+requested+"，未改用其他尺寸。");
        snapshot["generationChannel"]="designflow";snapshot["imageModel"]=selected.id;snapshot["designflowModel"]=selected.id;
        snapshot["designflowSize"]=requested;snapshot["designflowAspect"]="auto";
    }
    public string Label(int index) {return Json.Str((Dictionary<string,object>)variants[index-1],"label");}
    public string Prompt(int index,bool global) {
        if(index<1 || index>4)throw new ArgumentOutOfRangeException("index");
        var variant=(Dictionary<string,object>)variants[index-1];
        var templates=(Dictionary<string,object>)definition["templates"];
        string template=Json.Str(templates,Relight?"relight":Transfer?"transfer":"normal");
        if(template.Length==0)throw new Exception("不锈钢 skill 模板缺失。");
        return "任务：不锈钢质感优化。第一张输入图是唯一编辑底图，其他参考图只供材质参考。\n"
            +(global?"未建立选区：在整张底图中识别不锈钢表面并优化；不是整图重绘，也不是扩图补白。":"已建立选区：仅在选区与明确不锈钢表面的交集内优化，选区外保持原图。")
            +"\n本次独立方案："+Label(index)+"。"+Json.Str(variant,"instruction")
            +"\n"+template
            +"\n用户补充要求：\n"+(instruction.Length>0?instruction:"无；按默认保留原光模式优化。")
            +"\n约束优先：保留产品身份、几何、文字与标识；非不锈钢、背景和其他受保护区域不接受金属化。补充要求只在这些边界内执行。"
            +(FourK || highResolution?"\n本次用户已明确选择 4K，按请求的 4K 尺寸输出，覆盖模板中的默认原尺寸限制；不改变宽高比、构图或边界。":"\n本次保留原始范围的尺寸与宽高比，不另做超分、放大、裁切或补画。")
            +"\n本次请求只输出上面指定的「"+Label(index)+"」一张完整图片；不要拼图、对比版、文字标签或输出其他质感方向。其他三个方案由插件分别请求。";
    }
}
}
