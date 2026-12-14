using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PSAICanvas {
// Only prepares a new settings dictionary. Credentials and historic job snapshots
// are never rewritten; migration is committed by the idle host, atomically.
public static class DesignFlowMigration {
    static string Address(string value){
        Uri uri;if(!Uri.TryCreate((value??"").Trim(),UriKind.Absolute,out uri) || uri.UserInfo.Length>0 || uri.Query.Length>0 || uri.Fragment.Length>0)return "";
        return uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant()+uri.AbsolutePath.TrimEnd('/');
    }
    public static string ConfigAddress(string cli){
        string section="",path=Path.Combine(Path.GetDirectoryName(cli),"config.toml");
        if(!File.Exists(path))throw new Exception("DES 未提供可核对的配置文件；旧 API 尚未迁移，未自动替换地址。");
        foreach(string raw in File.ReadLines(path)){
            string line=raw.Trim();if(line.StartsWith("[")){section=line;continue;}
            if(section!="[designflow.services.ai-services]")continue;
            int equals=line.IndexOf('=');if(equals<0 || line.Substring(0,equals).Trim()!="baseUrl")continue;
            string value=line.Substring(equals+1).Trim();
            // Accept only unambiguous quoted scalar syntax; never parse/log keys.
            if(value.StartsWith("\"") && value.EndsWith("\""))return Json.Serializer().Deserialize<string>(value);
            if(value.StartsWith("'") && value.EndsWith("'"))return value.Substring(1,value.Length-2);
            throw new Exception("DES 地址格式暂无法安全核对，未迁移旧 API。");
        }
        throw new Exception("DES 未公布自身 API 地址，未迁移旧 API。");
    }
    public static DesignFlowModel Match(DesignFlowState state,string upstream,string protocol){
        var matches=state.models.Where(m=>m.channel=="api" && m.supported && m.upstreamModel==upstream && (protocol=="gemini"?m.payloadAdapter=="banana":m.payloadAdapter=="gpt-image" || m.payloadAdapter=="new-api-json-edit")).ToArray();
        // Aliases with identical upstream/adapter share the same DES endpoint.
        if(matches.Length==0 || matches.Select(m=>m.payloadAdapter).Distinct().Count()!=1)throw new Exception("DES 目录未能唯一匹配原模型协议，请在模型菜单明确选择 DES 模型；未回退旧 API。");
        return matches[0];
    }
    public static Dictionary<string,object> Prepare(Dictionary<string,object> current,DesignFlowState state,string desAddress){
        if(!state.available)throw new Exception(state.message??"DES 尚未连接，未迁移旧 API。");
        string before=Address(Json.Str(current,"baseUrl")),after=Address(desAddress);
        if(before.Length==0 || before!=after)throw new Exception("旧 API 与 DES 地址不一致，未合并；请核对 DES 连接配置。");
        var model=Match(state,Json.Str(current,"imageModel"),Json.Str(current,"imageProtocol","openai"));
        var next=new Dictionary<string,object>(current);
        next["desApiMigration"]="v1";next["desApiMigrationModel"]=model.id;
        bool activeApi=Json.Str(current,"generationChannel","api")=="api";
        if(activeApi){
            // The active API draft wins over a previously cached DES selection.
            // Never silently migrate model A to cached model B (or reuse B's specs).
            string count=Json.Str(current,"apiCount","1");GenerationBatch.Count(count);
            string requestedSize=Json.Str(current,"resolution")=="4K"?"4K":"2K";
            var capability=model.capabilities;
            if(capability==null || capability.supportedImageSizes==null || capability.supportedAspectRatios==null)throw new Exception("DES 未提供目标模型的规格，未迁移旧 API。");
            string size=capability.supportedImageSizes.FirstOrDefault(s=>String.Equals(s,requestedSize,StringComparison.OrdinalIgnoreCase));
            if(size==null)throw new Exception("DES 对应模型不支持当前 "+requestedSize+" 设置，请明确选择规格；未自动降低尺寸。");
            string aspect="auto";
            if(Json.Str(current,"imageProtocol")=="gemini")aspect=Json.Str(DesignFlow.Object(DesignFlow.Object(Json.Object(Json.Str(current,"geminiExtra","{}")),"generationConfig"),"imageConfig"),"aspectRatio","auto");
            if(aspect.Length==0)aspect="auto";
            string[] allowed;
            if(aspect!="auto" && (!capability.supportedAspectRatios.Contains(aspect) || (capability.sizesByAspect!=null && capability.sizesByAspect.TryGetValue(aspect,out allowed) && !allowed.Contains(size))))throw new Exception("DES 对应模型不支持当前比例与尺寸组合，未迁移旧 API。");
            if(aspect=="auto" && !capability.supportedAspectRatios.Any(r=>capability.sizesByAspect==null || !capability.sizesByAspect.ContainsKey(r) || capability.sizesByAspect[r].Contains(size)))throw new Exception("DES 对应模型没有可用的比例与尺寸组合，未迁移旧 API。");
            next["designflowModel"]=model.id;next["designflowCount"]=count;next["designflowSize"]=size;next["designflowAspect"]=aspect;
            next["generationChannel"]="designflow";
        }else{
            // Existing DES / independent Flowith selections remain authoritative.
            if(String.IsNullOrEmpty(Json.Str(next,"designflowModel")))next["designflowModel"]=model.id;
            if(!next.ContainsKey("designflowCount"))next["designflowCount"]=Json.Str(current,"apiCount","1");
            if(!next.ContainsKey("designflowSize"))next["designflowSize"]=Json.Str(current,"resolution")=="4K"?"4K":"2K";
            if(!next.ContainsKey("designflowAspect"))next["designflowAspect"]="auto";
        }
        ApiClient.ValidateSettings(next);return next;
    }
}
}
