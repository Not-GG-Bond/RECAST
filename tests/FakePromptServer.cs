using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using PSAICanvas;
class FakePromptServer {
    static string thread="prompt-thread",log=Environment.GetEnvironmentVariable("PSAIFILL_PROMPT_TEST_LOG");
    static void Send(object data){Console.WriteLine(Json.Encode(data));}
    static void Event(string method,object data){Send(new{method=method,@params=data});}
    static void Log(object data){if(!string.IsNullOrEmpty(log))File.AppendAllText(log,Json.Encode(data)+"\n",Encoding.UTF8);}
    static void Main(){Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);string line;
        while((line=Console.ReadLine())!=null){var m=Json.Object(line);string method=Json.Str(m,"method");object id=m.ContainsKey("id")?m["id"]:null;var p=CodexRpc.GetObject(m,"params")??new Dictionary<string,object>();
            if(method=="initialize"){Send(new{id=id,result=new{}});continue;}
            if(method=="account/read"){Send(new{id=id,result=new{account=new{type="chatgpt"},requiresOpenaiAuth=true}});continue;}
            if(method=="model/list"){
                object[] models=Json.Str(p,"cursor").Length==0?new object[]{new{model="text-only",inputModalities=new[]{"text"}}}:new object[]{new{model="gpt-6.1-sol",inputModalities=new[]{"text","image"},isDefault=true,defaultReasoningEffort="medium",supportedReasoningEfforts=new[]{new{reasoningEffort="medium"},new{reasoningEffort="max"},new{reasoningEffort="ultra"}}}};
                Send(new{id=id,result=new{data=models,nextCursor=Json.Str(p,"cursor").Length==0?"page-2":null}});continue;
            }
            if(method=="thread/start"){Log(new{method=method,parameters=p});Send(new{id=id,result=new{thread=new{id=thread}}});continue;}
            if(method!="turn/start")continue;
            var inputs=Json.Array(p,"input").OfType<Dictionary<string,object>>().ToArray();string text=Json.Str(inputs[0],"text");
            var sizes=inputs.Where(x=>Json.Str(x,"type")=="localImage").Select(x=>{using(var image=Image.FromFile(Json.Str(x,"path")))return new[]{image.Width,image.Height};}).ToArray();
            Log(new{method=method,parameters=p,imageSizes=sizes});
            if(text.Contains("[disconnect]"))return;
            string turn="prompt-turn";Event("turn/started",new{threadId=thread,turn=new{id=turn,status="inProgress"}});
            if(!text.Contains("[early]"))Send(new{id=id,result=new{turn=new{id=turn,status="inProgress"}}});
            if(text.Contains("[slow]"))continue;
            Event("item/agentMessage/delta",new{threadId=thread,turnId=turn,itemId="final",delta="This partial draft must never generate"});
            Event("item/completed",new{threadId="unrelated",turnId=turn,item=new{id="bad",type="agentMessage",text="WRONG THREAD"}});
            Event("item/completed",new{threadId=thread,turnId="other-turn",item=new{id="bad",type="agentMessage",text="WRONG TURN"}});
            if(text.Contains("[tool]"))Event("item/started",new{threadId=thread,turnId=turn,item=new{id="tool",type="commandExecution"}});
            string prompt="将鸡肉过焦发黑的表面调整为熟透、嫩滑的浅金黄色，保留烤制纹理、食材数量、锅具结构、场景构图与光照。";
            object[] items=text.Contains("[empty]")?new object[0]:new object[]{new{id="final",type="agentMessage",text="```text\n"+prompt+"\n```"}};
            Event("turn/completed",new{threadId=thread,turn=new{id=turn,status=text.Contains("[fail]")?"failed":"completed",items=items,error=text.Contains("[fail]")?new{message="fixture understanding failed"}:null}});
            Event("item/agentMessage/delta",new{threadId=thread,turnId=turn,itemId="final",delta="LATE"});
            if(text.Contains("[early]"))Send(new{id=id,result=new{turn=new{id=turn,status="inProgress"}}});
        }
    }
}
