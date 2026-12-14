using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using PSAICanvas;
class FakeCodexServer {
    static readonly object gate=new object();
    static string turn="",thread="fixture-thread";static bool initialized,resumed;
    static void Send(object value){lock(gate)Console.WriteLine(Json.Encode(value));}
    static void Event(string method,object data){Send(new{method=method,@params=data});}
    static void Reply(object id,object result){Send(new{id=id,result=result});}
    static void Main(){Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);string line;
        while((line=Console.ReadLine())!=null){var m=Json.Object(line);string method=Json.Str(m,"method");object id=m.ContainsKey("id")?m["id"]:null;var p=CodexRpc.GetObject(m,"params")??new Dictionary<string,object>();
            if(method=="initialize"){Reply(id,new{userAgent="fixture"});continue;}
            if(method=="initialized"){initialized=true;continue;}
            if(method.Length==0){File.AppendAllText("server-requests.log",line+"\n");continue;}
            if(!initialized){Send(new{id=id,error=new{code=-1,message="Missing initialized"}});continue;}
            if(method=="account/read"){Reply(id,new{account=new{type="chatgpt"},requiresOpenaiAuth=true});continue;}
            if(method=="model/list"){Reply(id,new{data=new object[]{
                new{model="fixture-model",displayName="Fixture Codex",isDefault=true,inputModalities=new[]{"text","image"},defaultReasoningEffort="medium",supportedReasoningEfforts=new[]{new{reasoningEffort="low",description="Low"},new{reasoningEffort="medium",description="Medium"},new{reasoningEffort="high",description="High"},new{reasoningEffort="xhigh",description="Extra high"}}},
                new{model="fixture-fast",displayName="Fixture Fast",isDefault=false,inputModalities=new[]{"text","image"},defaultReasoningEffort="low",supportedReasoningEfforts=new[]{new{reasoningEffort="low",description="Low"},new{reasoningEffort="high",description="High"}}},
                new{model="fixture-legacy",displayName="Fixture Legacy",isDefault=false,inputModalities=new[]{"text"}},
                new{model="gpt-6.1-sol",displayName="GPT-6.1-Sol",isDefault=false,inputModalities=new[]{"text","image"},defaultReasoningEffort="medium",supportedReasoningEfforts=new[]{new{reasoningEffort="low",description="Low"},new{reasoningEffort="medium",description="Medium"},new{reasoningEffort="high",description="High"},new{reasoningEffort="xhigh",description="Extra high"},new{reasoningEffort="max",description="Max"},new{reasoningEffort="ultra",description="Ultra"}}}
            },nextCursor=(string)null});continue;}
            if(method=="skills/list"){
                string root=Path.GetFullPath("fixture-skills");Directory.CreateDirectory(root);
                string style=Path.Combine(root,"style-SKILL.md"),other=Path.Combine(root,"other-SKILL.md");
                File.WriteAllText(style,"Fixture style rules: answer SKILL_LOADED");File.WriteAllText(other,"Other rules");
                File.AppendAllText("requests.log","skills/list forceReload="+Json.Bool(p,"forceReload")+"\n");
                Reply(id,new{data=new[]{new{cwd=Environment.CurrentDirectory,skills=new[]{
                    new{name="fixture-style",path=style,description="Fixture style dialogue",enabled=!File.Exists("disable-skill.txt"),scope="user",@interface=new{displayName="质感对话",shortDescription="分析材质并编写提示词"}},
                    new{name="fixture-other",path=other,description="Other",enabled=true,scope="user",@interface=new{displayName="构图建议",shortDescription="构图测试"}},
                    new{name="fixture-disabled",path=other,description="Disabled",enabled=false,scope="user",@interface=new{displayName="禁用技能",shortDescription="不应显示"}}
                },errors=new object[0]}}});continue;
            }
            if(method=="thread/start" || method=="thread/resume"){
                if(Json.Str(p,"sandbox")!="read-only" || Json.Str(p,"approvalPolicy")!="never" || !Json.Str(p,"baseInstructions").Contains("Photoshop"))throw new Exception("Chat policy missing");
                resumed=method=="thread/resume";File.AppendAllText("requests.log",method+"\n");Reply(id,new{thread=new{id=thread}});continue;
            }
            if(method=="turn/interrupt"){File.AppendAllText("requests.log",method+"\n");Reply(id,new{});Complete(turn,"interrupted",null);continue;}
            if(method=="turn/start") {
                if(Json.Str(p,"model")!="fixture-legacy" && Json.Str(p,"summary")!="auto")throw new Exception("Readable reasoning summaries must be requested through the official summary parameter");
                var policy=CodexRpc.GetObject(p,"sandboxPolicy");if(Json.Str(policy,"type")!="readOnly")throw new Exception("Turn policy missing");
                if(Json.Str(p,"model")=="fixture-legacy" && p.ContainsKey("effort"))throw new Exception("Legacy models must omit effort overrides");
                var input=Json.Array(p,"input");string text=Json.Str((Dictionary<string,object>)input[0],"text");
                foreach(var entry in input){var image=(Dictionary<string,object>)entry;if(Json.Str(image,"type")=="localImage" && !File.Exists(Json.Str(image,"path")))throw new Exception("Missing image bytes");}
                var invoked=input.OfType<Dictionary<string,object>>().Where(x=>Json.Str(x,"type")=="skill").ToArray();
                foreach(var skill in invoked)if(!File.Exists(Json.Str(skill,"path")) || !text.Contains("$"+Json.Str(skill,"name")))throw new Exception("Skill instructions or invocation missing");
                File.AppendAllText("requests.log","turn/start "+text+" images="+input.OfType<Dictionary<string,object>>().Count(x=>Json.Str(x,"type")=="localImage")+" effort="+Json.Str(p,"effort")+" skills="+string.Join(",",invoked.Select(x=>Json.Str(x,"name")))+"\n",Encoding.UTF8);
                var imageLabels=input.OfType<Dictionary<string,object>>().Where(x=>Json.Str(x,"type")=="text").Skip(1).Select(x=>Json.Str(x,"text")).ToArray();
                if(imageLabels.Length>0)File.AppendAllText("requests.log","image-labels "+string.Join("|",imageLabels)+"\n",Encoding.UTF8);
                if(text=="disconnect"){Environment.Exit(0);return;}
                if(text=="reject-late")Thread.Sleep(250);
                if(text=="reject" || text=="reject-late"){Send(new{id=id,error=new{code=-1,message="fixture rejected"}});continue;}
                turn=Guid.NewGuid().ToString("N");string own=turn;
                Event("turn/started",new{threadId=thread,turn=new{id=own,status="inProgress"}});
                if(text=="slow-start")Thread.Sleep(450);
                if(text!="early")Reply(id,new{turn=new{id=own,status="inProgress"}});
                if(text=="slow" || text=="slow-start")continue;
                if(text=="activity"){
                    Event("item/started",new{threadId=thread,turnId=own,item=new{id=own+"-reasoning",type="reasoning",summary=new string[0]}});
                    Event("item/reasoning/summaryTextDelta",new{threadId="other-thread",turnId=own,itemId="wrong",summaryIndex=0,delta="WRONG SUMMARY"});
                    Event("item/reasoning/summaryTextDelta",new{threadId=thread,turnId=own,itemId=own+"-reasoning",summaryIndex=0,delta="临时摘要"});
                    Event("item/reasoning/textDelta",new{threadId=thread,turnId=own,itemId=own+"-reasoning",contentIndex=0,delta="RAW_REASONING_MUST_NOT_DISPLAY"});
                    Event("error",new{threadId=thread,turnId=own,willRetry=true,error=new{message="Reconnecting... 1/5"}});
                    Thread.Sleep(1100);
                    Event("item/completed",new{threadId=thread,turnId=own,item=new{id=own+"-reasoning",type="reasoning",summary=new[]{"核对产品结构与光照。"},content=new[]{"RAW_REASONING_MUST_NOT_DISPLAY"}}});
                }
                Event("item/agentMessage/delta",new{threadId="other-thread",turnId=own,itemId="wrong",delta="WRONG THREAD"});
                Event("item/agentMessage/delta",new{threadId=thread,turnId="other-turn",itemId="wrong",delta="WRONG TURN"});
                if(text=="fail"){Complete(own,"failed",new{message="fixture failed"});continue;}
                Event("item/agentMessage/delta",new{threadId=thread,turnId=own,itemId=own+"-item",delta="中文流式"});
                Thread.Sleep(80);
                string answer=invoked.Length>0?"SKILL_LOADED "+string.Join(",",invoked.Select(x=>Json.Str(x,"name"))):text=="恢复"?(resumed?"恢复成功":"未恢复"):text=="中文测试"?"中文最终回复":text=="html"?"<img src=x onerror=alert(1)>安全文本":text=="markdown"?"## 烤箱料理建议\n\n- **肉类**：烤鸡、鸡翅\n- **蔬菜**：土豆、胡萝卜\n\n典型的是 **sheet pan dinner（一盘烤晚餐）**。\n\n| 食材 | 做法 |\n| --- | --- |\n| 土豆 | 烤制 |\n\n```text\n金属烤盘，自然光，保持产品结构不变。\n```\n\n[文档](https://example.com/docs)\n\n[不安全](javascript:alert(1))\n\n![远程](https://example.com/track.png)":text;
                if(text=="只垫图1+图3。图2是产品卡（固定垫图）。图4是需要的画面")answer="画面理解：图4的动作转为文字。\n\n垫图：**本次选择图1＋图3，图2沿用固定产品卡设置。**图4仅用于分析，相关画面要求已转成文字。\n\n可直接复制的画面提示词：\n\n```text\n银色烤盘，双手戴隔热手套从烤箱取出，保持产品结构与光影。\n```";
                Event("item/completed",new{threadId=thread,turnId=own,item=new{id=own+"-item",type="agentMessage",text=answer}});
                Complete(own,"completed",null);
                Event("item/agentMessage/delta",new{threadId=thread,turnId=own,itemId=own+"-item",delta="LATE"});
                if(text=="early")Reply(id,new{turn=new{id=own,status="inProgress"}});
            }
        }
    }
    static void Complete(string id,string status,object error){Event("turn/completed",new{threadId=thread,turn=new{id=id,status=status,error=error}});}
}
