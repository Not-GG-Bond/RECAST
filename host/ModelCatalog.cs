using System;
using System.Collections.Generic;
using System.Linq;

namespace PSAICanvas {
public sealed class ImageModelPreset {
    public string id { get; set; }
    public string label { get; set; }
    public string protocol { get; set; }
    public string capabilityProfile { get; set; }
    public bool supportsResolutionTiers { get { return ModelCatalog.SupportsResolutionTiers(id,protocol); } }
}
public static class ModelCatalog {
    // This describes the adapter we have implemented, not a claim about every
    // upstream model's maximum output. Unknown adapters use platform/default
    // parameters until their explicit size contract has been verified.
    public static bool SupportsResolutionTiers(string id,string protocol) {
        return protocol=="gemini" || id=="gpt-image-2.5-sunburst" || id=="seedream-5-pro";
    }
    public const string DefaultBaseUrl = "https://api.juaihub.cn/v1";
    public const string DefaultModel = "gemini-nano-banana-2.1";
    public const string Banana3 = "gemini-nano-banana-3";
    public static readonly ImageModelPreset[] Presets = {
        new ImageModelPreset { id="gemini-3.1-flash-image-preview", label="Banana 2", protocol="gemini" },
        new ImageModelPreset { id="gpt-image-2.5-sunburst", label="Image 2.5", protocol="openai" },
        new ImageModelPreset { id=DefaultModel, label="Banana 2.1", protocol="gemini" },
        new ImageModelPreset { id=Banana3, label="Banana 3", protocol="gemini", capabilityProfile="banana-3" },
        new ImageModelPreset { id="gemini-3-pro-image-preview", label="Banana pro", protocol="gemini" },
        new ImageModelPreset { id="seedream-5-pro", label="即梦", protocol="openai" }
    };
    public static ImageModelPreset Find(string id) { return Presets.FirstOrDefault(p=>p.id==id); }
    // The published banana-3 directory identifies its adapter, but supplies no
    // pixel-frame table. Do not infer Banana 2's rounded dimensions from Gemini
    // protocol alone. Returned pixels remain authoritative for normalization.
    public static bool HasLegacyBananaFrame(string id) {
        return id==DefaultModel || id=="gemini-3.1-flash-image-preview" || id=="gemini-3-pro-image-preview";
    }
    public static ImageModelPreset[] For(IDictionary<string,object> settings) {
        if(!settings.ContainsKey("apiModelCatalog"))return Presets;
        var list=Json.Array(settings,"apiModelCatalog").OfType<Dictionary<string,object>>()
            .Select(m=>{
                string id=Json.Str(m,"id"),label=Json.Str(m,"label"),protocol=Json.Str(m,"protocol");
                var preset=Find(id);
                if(preset!=null && (string.IsNullOrWhiteSpace(label) || string.Equals(label,id,StringComparison.OrdinalIgnoreCase)))label=preset.label;
                return new ImageModelPreset{id=id,label=label,protocol=protocol,capabilityProfile=Json.Str(m,"capabilityProfile",preset==null?"":preset.capabilityProfile)};
            })
            .Where(m=>m.id.Length>0 && (m.protocol=="openai" || m.protocol=="gemini"))
            .Concat(Presets)
            .GroupBy(m=>m.protocol+":"+m.id).Select(g=>g.First()).ToArray();
        return list.Length>0?list:Presets;
    }
    // Keep only public billing fields. Never persist the raw provider object.
    internal static Dictionary<string,object> PublicPrice(Dictionary<string,object> model,bool nested){
        var price=new Dictionary<string,object>();
        foreach(string field in new[]{"free","isFree","generationBatchSize","creditsPerImage","creditCostPerImage","creditsPerGroup","groupCredits","creditCost","estimatedCredits"}){
            object raw;if(!model.TryGetValue(field,out raw))continue;
            if(field=="free"||field=="isFree"){if(raw is bool)price[field]=raw;continue;}
            decimal number;if(decimal.TryParse(Json.Str(model,field),System.Globalization.NumberStyles.Number & ~System.Globalization.NumberStyles.AllowThousands,System.Globalization.CultureInfo.InvariantCulture,out number)&&number>0)price[field]=number;
        }
        foreach(string field in new[]{"priceUnit","creditUnit","creditsUnit","billingUnit","unit","estimatedCreditsUnit","estimateUnit","estimateScope","pricingScope","priceScope"}){
            string unit=Json.Str(model,field).Trim().ToLowerInvariant().Replace(' ','_');
            if(new[]{"free","image","per_image","per-image","张","group","per_group","per-group","组","request","preflight"}.Contains(unit))price[field]=unit;
        }
        if(!nested)return price;
        foreach(string key in new[]{"byResolution","pricingByResolution","priceByResolution","bySize","pricingBySize","priceBySize","resolutions","sizes","byMode","pricingByMode","priceByMode","modes"}){
            object value;if(!model.TryGetValue(key,out value))continue;
            var map=value as Dictionary<string,object>;if(map==null)continue;
            var tiers=new Dictionary<string,object>();
            foreach(string tier in new[]{"auto","default","1K","2K","4K","edit","expand","generate","fill"}){
                object child;if(!map.TryGetValue(tier,out child)||!(child is Dictionary<string,object>))continue;
                var item=PublicPrice((Dictionary<string,object>)child,false);if(item.Count>0)tiers[tier]=item;
            }
            if(tiers.Count>0)price[key]=tiers;
        }
        return price;
    }
    static Dictionary<string,object> DirectEntry(Dictionary<string,object> m){
        var result=new Dictionary<string,object>{{"id",Json.Str(m,"upstreamModelId",Json.Str(m,"upstreamModel"))},{"label",Json.Str(m,"label",Json.Str(m,"displayName"))},{"protocol",Json.Str(m,"payloadAdapter")=="banana"?"gemini":"openai"},{"capabilityProfile",Json.Str(m,"capabilityProfile")}};
        foreach(var pair in PublicPrice(m,true))result[pair.Key]=pair.Value;
        foreach(string key in new[]{"pricing","price"}){
            object value;if(!m.TryGetValue(key,out value)||!(value is Dictionary<string,object>))continue;
            var price=PublicPrice((Dictionary<string,object>)value,true);if(price.Count>0){result["pricing"]=price;break;}
        }
        return result;
    }
    public static Dictionary<string,object> ImportDirect(Dictionary<string,object> current,Dictionary<string,object> directory,string sourceAddress) {
        var own=ApiClient.ValidateUrl(Json.Str(current,"baseUrl"));var source=ApiClient.ValidateUrl(sourceAddress);
        if(!String.Equals(own.GetLeftPart(UriPartial.Authority),source.GetLeftPart(UriPartial.Authority),StringComparison.OrdinalIgnoreCase) || own.AbsolutePath.TrimEnd('/')!=source.AbsolutePath.TrimEnd('/') || own.Query.Length>0 || source.Query.Length>0)
            throw new Exception("保存的模型目录与插件 API 地址不一致，未导入或更换接口。");
        var entries=Json.Array(directory,"apiModels").OfType<Dictionary<string,object>>()
            .Where(m=>Json.Str(m,"kind")=="image" && Json.Str(m,"channel")=="api" && (!m.ContainsKey("enabled") || Json.Bool(m,"enabled",true)))
            .Where(m=>new[]{"banana","gpt-image"}.Contains(Json.Str(m,"payloadAdapter")))
            .Select(DirectEntry)
            .Where(m=>Json.Str(m,"id").Length>0).GroupBy(m=>Json.Str(m,"protocol")+":"+Json.Str(m,"id")).Select(g=>g.First()).ToArray();
        var next=new Dictionary<string,object>(current);next["apiModelCatalog"]=entries;next["apiRouting"]="direct-v1";
        // Import only public model metadata. Keep the plugin's own endpoint/key,
        // independent Flowith account and local-channel selections unchanged.
        var active=Json.Array(directory,"apiModels").OfType<Dictionary<string,object>>().FirstOrDefault(m=>Json.Str(m,"id")==Json.Str(current,"designflowModel"));
        if(Json.Str(current,"generationChannel")=="designflow" && active!=null && Json.Str(active,"channel")=="api") {
            string id=Json.Str(active,"upstreamModelId",Json.Str(active,"upstreamModel"));var model=For(next).FirstOrDefault(m=>m.id==id);
            if(model==null)throw new Exception("当前云端模型协议尚不支持直连，请明确选择其他模型。");
            next["imageModel"]=model.id;next["imageProtocol"]=model.protocol;next["generationChannel"]="api";next["apiCount"]=Json.Str(current,"designflowCount","1");
            next["apiCountExplicit"]=Json.Bool(current,"designflowCountExplicit",Json.Str(current,"designflowCount","1")!="1");
            string size=Json.Str(current,"designflowSize","2K");if(size!="2K" && size!="4K")throw new Exception("当前尺寸暂不支持直接迁移，请先选择 2K 或 4K。");next["resolution"]=size;
            if(Json.Str(current,"designflowAspect","auto")!="auto")throw new Exception("当前固定比例暂不支持自动迁移，请先选择跟随画面。");
        }
        return next;
    }
    public static void ApplyDefaults(Dictionary<string,object> settings) {
        if(string.IsNullOrWhiteSpace(Json.Str(settings,"generationChannel")))settings["generationChannel"]="api";
        if(string.IsNullOrWhiteSpace(Json.Str(settings,"baseUrl")))settings["baseUrl"]=DefaultBaseUrl;
        if(string.IsNullOrWhiteSpace(Json.Str(settings,"imageModel")))settings["imageModel"]=DefaultModel;
        if(string.IsNullOrWhiteSpace(Json.Str(settings,"imageProtocol"))) {
            var preset=Find(Json.Str(settings,"imageModel"));settings["imageProtocol"]=preset==null?"openai":preset.protocol;
        }
    }
    public static void Select(Dictionary<string,object> settings,string id) {
        var preset=For(settings).FirstOrDefault(p=>p.id==id);if(preset==null)throw new Exception("请选择列表中的模型；自定义模型请在 API 设置中填写。");
        settings["imageModel"]=preset.id;settings["imageProtocol"]=preset.protocol;
        if(!preset.supportsResolutionTiers && new[]{"2K","4K"}.Contains(Json.Str(settings,"resolution")))settings["resolution"]="auto";
    }
}
}
