using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PSAICanvas {
// UI-thread owned. Separates page lifetime from accepted host operations:
// hiding/reloading retires replies, but never retries or forgets a pending write.
internal sealed class NativePropertiesTransport : IDisposable {
    internal const string Page="https://recast-properties.local/native.html";
    readonly Func<string,Dictionary<string,object>,Task<object>> dispatch;
    readonly Func<Task<object>> health;
    readonly Action<object> post;
    readonly Action<int> onResize;
    readonly HashSet<string> active=new HashSet<string>();
    bool visible,dead,ready;
    string session="";
    long epoch;
    internal bool Ready {get{return ready && !dead;}}
    internal NativePropertiesTransport(Func<string,Dictionary<string,object>,Task<object>> dispatcher,Func<Task<object>> healthReader,Action<object> sender,Action<int> resizeHandler=null) {
        if(dispatcher==null || healthReader==null || sender==null)throw new ArgumentNullException("dispatcher/healthReader/sender");
        dispatch=dispatcher;health=healthReader;post=sender;onResize=resizeHandler;
    }
    internal void SetVisible(bool value) {
        if(dead || visible==value)return;
        visible=value;epoch++;
        if(ready)Post(new{lifecycle=value?"show":"hide"});
    }
    internal void Navigate() {
        if(dead)return;
        ready=false;session="";epoch++;
        // Keep accepted requests counted across renderer replacements. Their
        // finally blocks release capacity only when the real host work ends.
    }
    void Post(object value) {
        if(dead)return;
        var bound=Json.Object(Json.Encode(value));bound["session"]=session;post(bound);
    }
    bool Current(long revision,string page){return !dead && ready && visible && revision==epoch && page==session;}
    internal async Task Receive(string raw,string source) {
        if(dead || source!=Page)return;
        string id="",page="",key="";long revision=epoch;bool tracked=false;
        try {
            if(raw==null || raw.Length>16384)throw new Exception("属性请求过大");
            var message=Json.Object(raw);id=Json.Str(message,"id");page=Json.Str(message,"session");string path=Json.Str(message,"path");
            Guid parsed;if(!Guid.TryParseExact(page,"D",out parsed))return;
            if(path=="ready") {
                // Only navigation can replace the bound page. A queued old
                // handshake must not take over an already-ready renderer.
                if(ready && page!=session)return;
                if(!ready){session=page;ready=true;epoch++;}
                Post(new{lifecycle=visible?"show":"hide"});return;
            }
            if(!ready || !visible || page!=session)return;
            if(path=="resize") {
                object rbody;var rdata=message.TryGetValue("data",out rbody)?rbody as Dictionary<string,object>:null;
                object rawH;
                if(rdata!=null && rdata.TryGetValue("height",out rawH) && rawH!=null && onResize!=null) {
                    int h;
                    try{h=Convert.ToInt32(rawH);}catch{h=0;}
                    if(h>=220 && h<=900)onResize(h);
                }
                return;
            }
            if(id.Length==0 || id.Length>64)throw new Exception("属性请求编号无效");
            key=page+":"+id;
            // Do not send a second reply for a duplicate id: it could settle
            // the original promise before the accepted selection finishes.
            if(active.Contains(key))return;
            if(active.Count>=8)throw new Exception("属性窗正在处理请求，请稍后重试");
            if(path!="/v1/health" && path!="/v1/context" && path!="/v1/view" && path!="/v1/select" && path!="/v1/preview" && path!="/v1/upscale4k" && path!="/v1/reuse")throw new Exception("不支持的属性操作");
            active.Add(key);tracked=true;object value;
            if(path=="/v1/health")value=await health();
            else {
                object body;var payload=message.TryGetValue("data",out body)?body as Dictionary<string,object>:null;
                if(payload==null)throw new Exception("属性请求格式错误");
                var bound=new Dictionary<string,object>(payload);bound["panelRevision"]=PropertiesBridge.NativeCandidateRuntime;
                value=await dispatch(path,bound);
            }
            if(Current(revision,page))Post(new{id=id,ok=true,value=value});
        }catch(Exception ex){if(Current(revision,page))Post(new{id=id,ok=false,error=ex.Message});}
        finally{if(tracked)active.Remove(key);}
    }
    public void Dispose(){if(dead)return;dead=true;ready=false;epoch++;}
}
}
