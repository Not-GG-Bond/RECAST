using System;

namespace PSAICanvas {
// Transient only: never write a partial model reply to chat/history or a plan.
internal sealed class CreationStream {
    readonly object gate=new object();
    readonly string conversation,scene,version,id=Guid.NewGuid().ToString("N");
    string body="";bool closed;
    public CreationStream(string conversation,string scene,string version){this.conversation=conversation;this.scene=scene;this.version=version??"";}
    public bool Publish(string text){lock(gate){if(closed || text==body)return false;body=text;return true;}}
    public object View(string conversation,string scene,string version){lock(gate){return closed || body.Length==0 || this.conversation!=conversation || this.scene!=scene || this.version!=(version??"")?null:new{id="stream-"+id,role="assistant",text=body,streaming=true};}}
    public void Close(){lock(gate){closed=true;body="";}}
}
}
