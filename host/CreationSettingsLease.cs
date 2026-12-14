using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PSAICanvas {
// Process-local only. Never serialize credentials into chat, UI or recovery
// metadata. A lease is bound to one accepted scene/request and consumed once.
internal sealed class CreationSettingsLease {
    internal readonly Dictionary<string,object> settings;
    internal readonly string key,scene,request,id;
    internal readonly DateTime expires;
    internal CreationSettingsLease(Dictionary<string,object> source,string key,string scene,string request,DateTime now){
        settings=Json.Object(Json.Encode(source));this.key=key??"";this.scene=scene;this.request=request;
        id=Guid.NewGuid().ToString("N");expires=now.AddMinutes(35);
    }
}
internal sealed class CreationSettingsLeases {
    readonly Dictionary<string,CreationSettingsLease> pending=new Dictionary<string,CreationSettingsLease>();
    internal CreationSettingsLease Create(Dictionary<string,object> settings,string key,string scene,string request,DateTime now){
        if(string.IsNullOrEmpty(scene) || string.IsNullOrEmpty(request))throw new Exception("生成配置缺少原画面或请求编号。");
        foreach(var id in pending.Where(x=>x.Value.expires<=now).Select(x=>x.Key).ToArray())pending.Remove(id);
        if(pending.Values.Any(x=>x.scene==scene && x.request==request))throw new Exception("该请求已接收配置，不能重复准备。");
        if(pending.Count>=8)throw new Exception("仍有未完成的创作准备，请停止原请求后重试。");
        var lease=new CreationSettingsLease(settings,key,scene,request,now);pending.Add(lease.id,lease);return lease;
    }
    internal CreationSettingsLease Take(string id,string scene,string request,DateTime now){
        CreationSettingsLease lease;
        if(!pending.TryGetValue(id,out lease) || lease.scene!=scene || lease.request!=request)throw new Exception("本次生成配置未找到或与原请求不符，未改用当前设置提交。");
        pending.Remove(id);
        if(lease.expires<=now)throw new Exception("本次生成准备已超时，未改用当前设置提交。");
        return lease;
    }
    internal void Release(string id,string scene,string request){
        CreationSettingsLease lease;if(pending.TryGetValue(id,out lease) && lease.scene==scene && lease.request==request)pending.Remove(id);
    }
}
// Process-local proof, not a UI field or an exception-message heuristic. The
// window durably records a conservative submitted phase before entering the
// host; only this host boundary can prove that no provider send was attempted.
internal sealed class CreationNotSubmittedException : Exception {
    internal CreationNotSubmittedException(Exception original):base(original.Message,original){}
}
internal static class CreationSubmissionBoundary {
    internal static async Task<object> Run(Func<Action,Task<object>> generate){
        var gate=new object();bool active=true,started=false;
        Action starting=()=>{lock(gate){
            if(!active)throw new InvalidOperationException("创作提交凭据已过期，未发送请求。");
            started=true;
        }};
        try{return await generate(starting);}
        catch(Exception error){lock(gate){active=false;if(started)throw;throw new CreationNotSubmittedException(error);}}
        finally{lock(gate){active=false;}}
    }
}
}
