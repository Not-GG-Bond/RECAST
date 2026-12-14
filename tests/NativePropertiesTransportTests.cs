using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using PSAICanvas;

// Runs the production host gate, without creating a Form, handle or PS object.
class NativePropertiesTransportTests {
    sealed class Fixture : IDisposable {
        internal readonly List<Dictionary<string,object>> sent=new List<Dictionary<string,object>>();
        internal readonly List<TaskCompletionSource<object>> work=new List<TaskCompletionSource<object>>();
        internal readonly List<Dictionary<string,object>> inputs=new List<Dictionary<string,object>>();
        internal readonly NativePropertiesTransport gate;
        internal string session=Guid.NewGuid().ToString("D");
        internal int reads;
        internal Fixture(){gate=new NativePropertiesTransport((path,body)=>{inputs.Add(body);var t=new TaskCompletionSource<object>();work.Add(t);return t.Task;},()=>{reads++;return Task.FromResult<object>(new{version="test"});},value=>sent.Add(Json.Object(Json.Encode(value))));}
        internal Task Send(string id,string path,string page=null,object data=null,string source=null) {
            return gate.Receive(Json.Encode(new{id=id,path=path,session=page??session,data=data??new{context=new{docId=5,layerId=7},resultId="v2"}}),source??NativePropertiesTransport.Page);
        }
        internal async Task Open(){gate.SetVisible(true);await Send("","ready");sent.Clear();}
        public void Dispose(){gate.Dispose();}
    }
    static int checks;
    static void Check(bool value,string label){if(!value)throw new Exception(label);checks++;Console.WriteLine("PASS: "+label);}
    static bool Ok(Dictionary<string,object> value){return value.ContainsKey("ok") && (bool)value["ok"];}
    static async Task Run() {
        using(var f=new Fixture()) {
            await f.Send("1","/v1/health");Check(f.reads==0,"hidden/uninitialized gate never polls host");
            f.gate.SetVisible(true);await f.Send("","ready",source:"https://example.invalid/");Check(!f.gate.Ready,"foreign page cannot bind native transport");
            await f.Send("","ready",page:"not-a-uuid");Check(!f.gate.Ready,"invalid page identity cannot announce readiness");
            await f.Open();Check(f.gate.Ready,"real ready handshake binds current renderer");
            await f.Send("1","/v1/health");Check(f.reads==1 && Ok(f.sent.Last()) && Json.Str(f.sent.Last(),"session")==f.session,"health reply is tagged to actual page session");
            int before=f.sent.Count;await f.Send("","ready",Guid.NewGuid().ToString("D"));Check(f.sent.Count==before,"queued foreign handshake cannot replace current ready page");
            await f.Send("2","/generate");Check(!Ok(f.sent.Last()) && f.work.Count==0,"generation and arbitrary routes stay forbidden");
            await f.Send("3","/v1/view",data:new[]{1,2});Check(!Ok(f.sent.Last()) && f.work.Count==0,"invalid route payload fails without dispatch");
            var select=f.Send("4","/v1/select");
            var body=f.inputs.Last();var context=(Dictionary<string,object>)body["context"];
            Check(Json.Str(context,"docId")=="5" && Json.Str(context,"layerId")=="7" && Json.Str(body,"resultId")=="v2" && Json.Str(body,"panelRevision")==PropertiesBridge.NativeCandidateRuntime,"selection retains original target and bound runtime identity");
            before=f.sent.Count;await f.Send("4","/v1/select");Check(f.work.Count==1 && f.sent.Count==before,"duplicate in-flight id neither repeats write nor settles original prematurely");
            f.gate.SetVisible(false);f.gate.SetVisible(true);before=f.sent.Count;
            f.work[0].SetResult(new{selected="v2"});await select;Check(f.sent.Count==before,"reply accepted before hide cannot leak into reopened view");
            var old=f.Send("1","/v1/view");string oldPage=f.session;
            f.gate.Navigate();Check(!f.gate.Ready,"navigation invalidates readiness before new page can send");
            f.session=Guid.NewGuid().ToString("D");await f.Send("","ready");
            var fresh=f.Send("1","/v1/view");before=f.sent.Count;
            f.work[1].SetResult(new{layerId="old"});await old;Check(f.sent.Count==before,"old page response cannot reuse replacement page numeric id");
            f.work[2].SetResult(new{layerId="new"});await fresh;Check(Ok(f.sent.Last()) && Json.Str(f.sent.Last(),"session")==f.session,"new page receives only its own completed view");
            before=f.sent.Count;await f.Send("8","/v1/health",oldPage);Check(f.sent.Count==before && f.reads==1,"old-page commands cannot access host after replacement");
        }
        using(var f=new Fixture()) {
            await f.Open();var calls=new List<Task>();
            for(int i=0;i<8;i++)calls.Add(f.Send(i.ToString(),"/v1/view"));
            Check(f.work.Count==8,"bounded gate accepts eight actual pending requests");
            f.gate.Navigate();f.session=Guid.NewGuid().ToString("D");await f.Send("","ready");
            await f.Send("0","/v1/select");Check(f.work.Count==8 && !Ok(f.sent.Last()),"renderer reload cannot reset in-flight capacity and flood host");
            f.work[0].SetResult(new{});await calls[0];
            var next=f.Send("1","/v1/select");Check(f.work.Count==9,"one real completion releases exactly one slot for replacement page");
            f.work[8].SetException(new Exception("test busy"));await next;
            Check(!Ok(f.sent.Last()) && Json.Str(f.sent.Last(),"error")=="test busy","host failure returns to original request without stuck capacity");
            var retry=f.Send("2","/v1/select");Check(f.work.Count==10,"failed selection may be explicitly retried with a new id");
            int before=f.sent.Count;f.gate.Dispose();f.work[9].SetResult(new{});await retry;
            for(int i=1;i<8;i++)f.work[i].SetResult(new{});await Task.WhenAll(calls);
            Check(f.sent.Count==before && !f.gate.Ready,"dispose suppresses all late native replies and retires readiness");
            await f.Send("","ready");await f.Send("99","/v1/select");Check(f.work.Count==10,"closed transport cannot restart work through stale messages");
        }
        Console.WriteLine("Checks: "+checks+"; production host transport only; no window/PS/network.");
    }
    static int Main(){try{Run().GetAwaiter().GetResult();return 0;}catch(Exception ex){Console.WriteLine("FAIL: "+ex);return 1;}}
}
