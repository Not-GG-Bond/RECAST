using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using PSAICanvas;

// Test-owned stdio process only. Never contacts a model or Photoshop.
class FakeCreationPlannerServer {
    static string thread;static int sequence;
    static void Send(object value){Console.WriteLine(Json.Encode(value));}
    static void Event(string name,object value){Send(new{method=name,@params=value});}
    static void Main(){
        Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);
        string log=Environment.GetEnvironmentVariable("CREATION_PLANNER_TEST_LOG"),line;
        while((line=Console.ReadLine())!=null){
            var m=Json.Object(line);var p=CodexRpc.GetObject(m,"params");string method=Json.Str(m,"method");object id=m.ContainsKey("id")?m["id"]:null;
            if(method=="initialized")continue;
            var input=p==null?new object[0]:Json.Array(p,"input");string text=input.Length>0?Json.Str(input[0] as System.Collections.Generic.Dictionary<string,object>,"text"):"";
            File.AppendAllText(log+"."+Process.GetCurrentProcess().Id,Json.Encode(new{stamp=DateTime.UtcNow.Ticks,pid=Process.GetCurrentProcess().Id,method=method,thread=thread,text=text})+"\n");
            if(method=="initialize" || method=="account/read"){Send(new{id=id,result=new{account=new{type="fixture"}}});continue;}
            if(method=="model/list"){Send(new{id=id,result=new{data=new[]{new{model="fixture",isDefault=true,inputModalities=new[]{"text","image"},supportedReasoningEfforts=new object[0]}}}});continue;}
            if(method=="thread/start"){thread="t-"+Process.GetCurrentProcess().Id+"-"+(++sequence);Send(new{id=id,result=new{thread=new{id=thread}}});continue;}
            if(method!="turn/start")continue;
            if(text.Contains("[disconnect]"))return;
            string turn="v-"+sequence;
            Event("turn/started",new{threadId=thread,turn=new{id=turn}});Send(new{id=id,result=new{turn=new{id=turn}}});
            string body="观察：保持\"银色\"。\n第二行😀",answer=Json.Encode(new{prompt="SECRET-PROMPT",reply=body,suggestions=new object[0],stageSummary="本版本：银色保持；未决：背景"});
            int part=0;
            foreach(char c in answer){Event("item/agentMessage/delta",new{threadId=thread,turnId=turn,itemId="answer",delta=c.ToString()});if(++part==65 && text.Contains("[hold]"))Thread.Sleep(900);}
            Event("turn/completed",new{threadId=thread,turn=new{id=turn,status="completed",items=new[]{new{id="answer",type="agentMessage",text=answer}}}});
            Event("item/agentMessage/delta",new{threadId=thread,turnId=turn,itemId="answer",delta="LATE-LEAK"});
        }
    }
}
