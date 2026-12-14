using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using PSAICanvas;
class NativePropertiesConnectionTests {
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static Dictionary<string,object> Obj(object value){return Json.Object(Json.Encode(value));}
    static void Main(){try{Run().GetAwaiter().GetResult();}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}}
    static async Task Run(){
        int calls=0,selects=0;
        using(var bridge=new PropertiesBridge(0,(path,data)=>{calls++;if(path=="/v1/select")selects++;return Task.FromResult<object>(new{matched=true,context=new{docId=83,layerId=3},resultId=Json.Str(data,"resultId")});}))
        using(var connection=new NativePropertiesConnection(bridge.Port)) {
            using(var http=new HttpClient(new HttpClientHandler{UseProxy=false})) {
                var request=new HttpRequestMessage(HttpMethod.Post,"http://127.0.0.1:"+bridge.Port+"/v1/context");
                request.Headers.Add("X-AI-Fill-Panel","1");request.Content=new StringContent("{\"panelRevision\":\"generation-select-20261210\"}",Encoding.UTF8,"application/json");
                using(var reply=await http.SendAsync(request))Check((await reply.Content.ReadAsStringAsync()).Contains("\"ok\":true"),"Existing UXP runtime remains accepted");
            }
            var health=Obj(await connection.Health());Check(Json.Str(health,"panelRuntime")==PropertiesBridge.ExpectedPanelRuntime,"Actual UXP runtime remains independently reported");
            var payload=new Dictionary<string,object>{{"resultId","r16"},{"context",new{docId=83,layerId=3}}};
            var view=Obj(await connection.Request("/v1/select",payload));
            Check(Json.Str(view,"resultId")=="r16" && selects==1,"Candidate reaches the same dispatcher once with real bound selection payload");
            Check(!payload.ContainsKey("panelRevision"),"Transport does not mutate caller payload");
            health=Obj(await connection.Health());
            Check(Json.Str(health,"panelRuntime")==PropertiesBridge.ExpectedPanelRuntime && Json.Str(health,"nativeCandidateRuntime")==PropertiesBridge.NativeCandidateRuntime,"Native connection never claims Adobe panel loaded or overwrites UXP runtime evidence");
            int before=calls;bool refused=false;try{await connection.Request("/v1/generate",payload);}catch{refused=true;}
            Check(refused && calls==before,"Generation/arbitrary routes rejected before server dispatch");
            await connection.Request("/v1/view",new Dictionary<string,object>());
            await connection.Request("/v1/preview",payload);
            Check(selects==1,"View and preview reads never replay selection writes");
        }
    }
}
