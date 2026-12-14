using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using PSAICanvas;
class PropertiesBridgeTests {
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static Dictionary<string,object> Object(object value){return Json.Object(Json.Encode(value));}
    static string Send(int port,string path,string body,string extra="",string method="POST",string host=null){
        using(var client=new TcpClient("127.0.0.1",port))using(var stream=client.GetStream()){
            byte[] bytes=Encoding.UTF8.GetBytes(body);string head=method+" "+path+" HTTP/1.1\r\nHost: "+(host??"127.0.0.1:"+port)+"\r\nContent-Type: application/json\r\nX-AI-Fill-Panel: 1\r\nContent-Length: "+bytes.Length+"\r\n"+extra+"\r\n";
            stream.ReadTimeout=5000;byte[] raw=Encoding.ASCII.GetBytes(head);stream.Write(raw,0,raw.Length);stream.Write(bytes,0,bytes.Length);
            var response=new MemoryStream();int state=0;while(state<4){int value=stream.ReadByte();if(value<0)throw new Exception("Incomplete response headers");response.WriteByte((byte)value);state=value==(state%2==0?13:10)?state+1:value==13?1:0;}
            string responseHead=Encoding.ASCII.GetString(response.ToArray());int length=int.Parse(responseHead.Split(new[]{"\r\n"},StringSplitOptions.None).First(x=>x.StartsWith("Content-Length:")).Substring(15));
            byte[] bodyBytes=new byte[length];int offset=0;while(offset<length){int got=stream.Read(bodyBytes,offset,length-offset);if(got==0)throw new Exception("Incomplete response body");offset+=got;}
            return responseHead+Encoding.UTF8.GetString(bodyBytes);
        }
    }
    static void Main(string[] args){try{
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
        var items=new List<FillResult>();
        for(int i=1;i<=4;i++){
            string file="properties-"+i+".png";using(var bitmap=new Bitmap(60,40))bitmap.Save(Path.Combine(folder,file));
            items.Add(new FillResult{Id="id-"+i,File=file,Created="2026-10-26T21:00:00",Selected=i==4,Pending=i==4,Instruction="test",Meta=new Dictionary<string,object>{{"batchId","batch"},{"variant",i},{"variantCount",4},{"layerMode","single"},{"containerFile","variant-"+i+"-variant.psb"},{"docId",17},{"docName","old name"},{"layerId",20}}});
        }
        var context=new Dictionary<string,object>{{"docId",999},{"layerId",777},{"selectedCount",1},{"layerName","Renamed layer"},{"fileReference","variant-2-variant.psb"}};
        Check(LayerProperties.Resolve(items,context)==items[1],"embedded filename binds a renamed/reopened/copied layer without relying on stale document IDs");
        var view=Object(LayerProperties.View(items,context,new VariantGallery(folder),true));var choices=Json.Array(view,"items").Select(Object).ToArray();
        Check(choices.Length==4 && Json.Bool(choices[1],"selected") && !Json.Bool(choices[3],"selected") && Json.Bool(choices[3],"pending"),"preview selection follows actual embedded contents and exposes incremental pending alternatives");
        items[0].Meta["batchFailure"]="第 3 张：network failure";
        var partialView=Object(LayerProperties.View(items,context,new VariantGallery(folder),true));
        Check(Json.Str(partialView,"hint").Contains("第 3 张") && Json.Str(partialView,"hint").Contains("失败"),"saved partial batch exposes its terminal failure instead of claiming missing images are still arriving");
        var changed=new Dictionary<string,object>(context);changed["fileReference"]="unrelated.psb";Check(LayerProperties.Resolve(items,changed)==null,"replaced or unrelated smart objects cannot access the previous batch");
        changed=new Dictionary<string,object>(context);changed["selectedCount"]=2;Check(LayerProperties.Resolve(items,changed)==null,"multiple selected layers produce an empty properties view");
        Check(LayerProperties.SameContext(context,new Dictionary<string,object>(context))&&!LayerProperties.SameContext(context,changed),"selection writes require an exact live document/layer/content match");
        var shared=items.Take(3).Select((item,index)=>new FillResult{Id=item.Id,File=item.File,Created=item.Created,Meta=new Dictionary<string,object>(item.Meta)}).ToArray();
        for(int index=0;index<shared.Length;index++){shared[index].Meta["containerFile"]="one-batch-variants.psd";shared[index].Meta["containerFormat"]="psd-comps";shared[index].Meta["containerCompId"]=100+index;}
        var compContext=new Dictionary<string,object>(context);compContext["fileReference"]="one-batch-variants.psd";compContext["compID"]=101;
        Check(LayerProperties.Resolve(shared,compContext)==shared[1],"shared PSD resolves the actual placed layer comp instead of the last saved result");
        var copied=new Dictionary<string,object>(compContext);copied["layerId"]=778;copied["compID"]=100;
        Check(LayerProperties.Resolve(shared,copied)==shared[0],"duplicated smart object layers resolve independent comp choices from one PSD");
        changed=new Dictionary<string,object>(compContext);changed["compID"]=102;
        Check(!LayerProperties.SameContext(compContext,changed),"undo or external comp switching invalidates a queued properties selection");
        changed["compID"]=999;Check(LayerProperties.Resolve(shared,changed)==null,"unrecognized shared PSD comps cannot silently select an unrelated variation");
        int calls=0;string sharedTheme="light";using(var bridge=new PropertiesBridge(0,(path,data)=>{calls++;return Task.FromResult((object)new{matched=true,instruction="中文",items=new object[0]});},theme:()=>sharedTheme)){
            Check(Send(bridge.Port,"/v1/health","",method:"GET").Contains("\"protocol\":1"),"loopback health identifies the properties protocol");
            Check(Send(bridge.Port,"/v1/health","",method:"GET").Contains("\"uiTheme\":\"light\""),"properties health reads the shared light theme without exposing settings or credentials");
            sharedTheme="dark";Check(Send(bridge.Port,"/v1/health","",method:"GET").Contains("\"uiTheme\":\"dark\""),"properties health reflects the latest taskbar/chat theme without reopening the panel");
            Check(Send(bridge.Port,"/v1/view","{\"context\":{}}").Contains("仍缓存旧属性栏")&&calls==0,"cached native-button panels cannot receive or select incremental images after the update");
            Check(Send(bridge.Port,"/v1/view","{\"context\":{},\"panelRevision\":\"paged-cards-0145\"}").Contains("中文")&&calls==1,"actual local HTTP transport carries UTF-8 view data");
            Check(Send(bridge.Port,"/v1/select","{\"resultId\":\"id-2\",\"panelRevision\":\"paged-cards-0145\"}").Contains("\"ok\":true")&&calls==2,"only explicit selection messages reach the native dispatcher");
            string runtime=Send(bridge.Port,"/v1/health","",method:"GET");
            Check(runtime.Contains("\"panelRuntime\":\"paged-cards-0145\"")&&runtime.Contains("\"panelViewRequests\":1")&&runtime.Contains("\"panelSelectionRequests\":1"),"health distinguishes a loaded paged-panel runtime and actual preview/selection requests from package registration");
            Check(Send(bridge.Port,"/v1/view","{}","Origin: https://example.org\r\n").StartsWith("HTTP/1.1 403")&&calls==2,"web origins cannot read the local preview or select variants");
            Check(Send(bridge.Port,"/v1/view","{}",host:"other.invalid:"+bridge.Port).StartsWith("HTTP/1.1 403"),"Host validation rejects DNS rebinding requests");
            Check(Send(bridge.Port,"/v1/generate","{}").StartsWith("HTTP/1.1 404")&&calls==2,"bridge exposes no generation, credentials or arbitrary Photoshop execution endpoint");
            Check(Send(bridge.Port,"/v1/view",new string('x',17000)).StartsWith("HTTP/1.1 400")&&calls==2,"oversized requests are refused before dispatch");
            Check(Send(bridge.Port,"/v1/view","{\"context\":{},\"panelRevision\":\"static-cards-0344\"}").Contains("中文")&&calls==3,"a cached safe static-card panel remains usable across an in-session host update");
            Check(Send(bridge.Port,"/v1/health","",method:"GET").Contains("\"panelRuntime\":\"static-cards-0344\""),"compatibility never misreports an old panel as the new paged runtime");
            Check(Send(bridge.Port,"/v1/view","{\"context\":{},\"panelRevision\":\""+PropertiesBridge.ExpectedPanelRuntime+"\"}").Contains("中文")&&calls==4,"concurrent-selection runtime is accepted alongside cached safe panels");
            Check(Send(bridge.Port,"/v1/health","",method:"GET").Contains("\"expectedPanelRuntime\":\""+PropertiesBridge.ExpectedPanelRuntime+"\""),"health exposes the required generation-time selection runtime without disguising global busy");
        }
        int revisionCalls=0;using(var bridge=new PropertiesBridge(0,(path,data)=>{revisionCalls++;return Task.FromResult((object)new{path=path});})){
            Func<Dictionary<string,object>> health=()=>Json.Object(Send(bridge.Port,"/v1/health","",method:"GET").Split(new[]{"\r\n\r\n"},2,StringSplitOptions.None)[1]);
            Func<string,string,string> post=(path,revision)=>Send(bridge.Port,path,Json.Encode(new{panelRevision=revision}));
            post("/v1/view",PropertiesBridge.ExpectedPanelRuntime);
            post("/v1/material","paged-cards-0145");
            var state=health();
            Check(Json.Str(state,"panelRuntime")==PropertiesBridge.ExpectedPanelRuntime && Json.Str(state,"materialRuntime")=="paged-cards-0145","legacy material cannot overwrite the actual new panel renderer diagnostic");
            post("/v1/context",PropertiesBridge.NativeCandidateRuntime);state=health();
            Check(Json.Str(state,"nativeCandidateRuntime")==PropertiesBridge.NativeCandidateRuntime && Json.Str(state,"panelRuntime")==PropertiesBridge.ExpectedPanelRuntime && Json.Str(state,"materialRuntime")=="paged-cards-0145","native context keeps native, UXP and material runtime identities independent");
            post("/v1/material",PropertiesBridge.ExpectedPanelRuntime);state=health();
            Check(Json.Str(state,"materialRuntime")==PropertiesBridge.ExpectedPanelRuntime && Json.Str(state,"panelRuntime")==PropertiesBridge.ExpectedPanelRuntime,"material reports its actual caller revision without assuming the renderer revision");
            foreach(string path in new[]{"/v1/view","/v1/context","/v1/select","/v1/preview","/v1/material"}){
                foreach(string invalid in new[]{"","unknown-runtime"}){
                    int before=revisionCalls;string reply=post(path,invalid);state=health();
                    Check(reply.Contains("\"ok\":false") && revisionCalls==before,"missing or unknown revision is rejected independently on "+path+" ["+invalid+"]");
                    Check(Json.Str(state,"panelRuntime")==PropertiesBridge.ExpectedPanelRuntime && Json.Str(state,"nativeCandidateRuntime")==PropertiesBridge.NativeCandidateRuntime && Json.Str(state,"materialRuntime")==PropertiesBridge.ExpectedPanelRuntime,"rejected "+path+" preserves all last valid runtime identities ["+invalid+"]");
                }
            }
            state=health();
            Check(Convert.ToInt32(state["panelViewRequests"])==1 && Convert.ToInt32(state["panelContextRequests"])==1 && Convert.ToInt32(state["panelSelectionRequests"])==0,"rejected revisions neither count as real requests nor inherit a previous caller's valid revision");
            post("/v1/select","static-cards-0344");state=health();
            Check(Json.Str(state,"panelRuntime")=="static-cards-0344" && Json.Str(state,"materialRuntime")==PropertiesBridge.ExpectedPanelRuntime && Json.Str(state,"nativeCandidateRuntime")==PropertiesBridge.NativeCandidateRuntime && Convert.ToInt32(state["panelSelectionRequests"])==1,"safe legacy selection remains usable and accurately identified after mixed transport traffic");
        }
    }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
