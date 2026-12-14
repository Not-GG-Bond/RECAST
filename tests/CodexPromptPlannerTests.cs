using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
class CodexPromptPlannerTests {
    static int passed;static string folder,log,server;
    static void Check(bool value,string text){if(!value)throw new Exception(text);passed++;Console.WriteLine("PASS: "+text);}
    static string ImageData(){using(var image=new Bitmap(3000,2000))using(var output=new MemoryStream()){using(var g=Graphics.FromImage(image))g.Clear(Color.SteelBlue);image.Save(output,ImageFormat.Png);return "data:image/png;base64,"+Convert.ToBase64String(output.ToArray());}}
    static Dictionary<string,object>[] Events(){return File.Exists(log)?File.ReadAllLines(log).Where(x=>x.Length>0).Select(Json.Object).ToArray():new Dictionary<string,object>[0];}
    static async Task Fail(CodexPromptPlanner planner,string text,string image,CodexPromptPreferences options,string contains){bool failed=false;int before=Events().Count(x=>Json.Str(x,"method")=="turn/start");try{await planner.Plan(text,new[]{image},options,CancellationToken.None);}catch(Exception e){failed=e.Message.Contains(contains);}Check(failed,"Rejects "+text+" with a concrete error");if(text=="invalid model" || text=="invalid effort" || text=="nonvision")Check(Events().Count(x=>Json.Str(x,"method")=="turn/start")==before,"Invalid chat choice never submits a model turn");}
    static async Task Run(string[] args){folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);server=Path.GetFullPath(args[1]);log=Path.Combine(folder,"protocol.jsonl");Environment.SetEnvironmentVariable("PSAIFILL_PROMPT_TEST_LOG",log);
        File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{model="gpt-6.1-sol",effort="max",executable=server,messages=new[]{new{text="Private conversation must not be included"}}}),Encoding.UTF8);
        var options=CodexPromptPreferences.Read(folder);Check(options.model=="gpt-6.1-sol" && options.effort=="max","Existing chat model/max are read without a new selector");
        byte[] history=File.ReadAllBytes(Path.Combine(folder,"chat.json"));
        var planner=new CodexPromptPlanner(folder);string image=ImageData();string[] images={image,image};
        var result=await planner.Plan("鸡肉太焦了，希望嫩一点 [early]",images,options,CancellationToken.None,new[]{7});
        Check(result.Model==options.model && result.Effort=="max" && result.Prompt.StartsWith("将鸡肉") && !result.Prompt.Contains("```"),"Exact max effort produces the authoritative prompt even if completion precedes turn/start reply");
        var events=Events();var start=CodexRpc.GetObject(events.First(x=>Json.Str(x,"method")=="thread/start"),"parameters");var turn=events.Last(x=>Json.Str(x,"method")=="turn/start");var parameters=CodexRpc.GetObject(turn,"parameters");
        Check(Json.Bool(start,"ephemeral") && Json.Str(start,"sandbox")=="read-only" && Json.Str(start,"approvalPolicy")=="never","Understanding uses a private ephemeral conversation with chat-only policy");
        Check(Json.Str(parameters,"model")==options.model && Json.Str(parameters,"effort")=="max","Actual turn/start receives the chat-selected model and max strength");
        var inputs=Json.Array(parameters,"input").OfType<Dictionary<string,object>>().ToArray();
        Check(inputs.Any(x=>Json.Str(x,"text").Contains("参考图7")) && !inputs.Any(x=>Json.Str(x,"text").Contains("Private conversation")),"Sparse reference identity is preserved and normal conversation history stays private");
        Check(Json.Array(turn,"imageSizes").All(x=>((System.Collections.IEnumerable)x).Cast<object>().Select(Convert.ToInt32).Max()<=1536) && images.All(x=>x==image),"Only visual analysis copies are resized; generation originals remain byte-identical");
        Check(File.ReadAllBytes(Path.Combine(folder,"chat.json")).SequenceEqual(history) && !Directory.GetDirectories(Path.Combine(folder,"prompt-workspace")).Any(),"Understanding leaves chat history untouched and removes temporary image copies");
        CodexPromptPreferences.Save(folder,options.model,"ultra",server);options=CodexPromptPreferences.Read(folder);result=await planner.Plan("嫩一点",new[]{image},options,CancellationToken.None);
        Check(result.Effort=="ultra" && Json.Str(CodexRpc.GetObject(Events().Last(),"parameters"),"effort")=="ultra","Next request immediately follows the new ultra strength without lowering it");
        await Fail(planner,"invalid model",image,new CodexPromptPreferences{model="missing",effort="max",executable=server},"不可用");
        await Fail(planner,"invalid effort",image,new CodexPromptPreferences{model=options.model,effort="high",executable=server},"不匹配");
        await Fail(planner,"nonvision",image,new CodexPromptPreferences{model="text-only",executable=server},"不支持看图");
        foreach(string failure in new[]{"[empty]","[fail]","[tool]","[disconnect]"})await Fail(planner,failure,image,options,failure=="[empty]"?"可用提示词":failure=="[fail]"?"fixture understanding failed":failure=="[tool]"?"工具操作":"Codex");
        using(var cancel=new CancellationTokenSource()){
            var watch=Stopwatch.StartNew();var pending=planner.Plan("[slow]",new[]{image},options,cancel.Token);await Task.Delay(250);cancel.Cancel();
            bool canceled=false;try{await pending;}catch(OperationCanceledException){canceled=true;}
            Check(canceled && watch.Elapsed.TotalSeconds<4,"Stop cancels a turn waiting for completion promptly, without hanging");
        }
        Check(!Directory.GetDirectories(Path.Combine(folder,"prompt-workspace")).Any(),"Failure and cancellation also remove all private image workspaces");
        int beforeCancelled=Events().Length;using(var cancel=new CancellationTokenSource()){cancel.Cancel();try{await planner.Plan("already canceled",new[]{image},options,cancel.Token);}catch(OperationCanceledException){}}
        Check(Events().Length==beforeCancelled,"An already canceled request never starts a Codex turn");
        // Real chat selection persists its live choices; draft writes do not
        // rewrite the tiny checkpoint on every keystroke.
        string chatFolder=Path.Combine(folder,"session");Directory.CreateDirectory(chatFolder);File.WriteAllText(Path.Combine(chatFolder,"chat.json"),Json.Encode(new{executable=args[2]}));
        using(var chat=new CodexChatSession(chatFolder,action=>action())){
            await chat.Connect();chat.SetOptions("gpt-6.1-sol","max");var synced=CodexPromptPreferences.Read(chatFolder);
            Check(synced.model=="gpt-6.1-sol" && synced.effort=="max","Live chat option changes update the shared preference checkpoint");
            string checkpoint=Path.Combine(chatFolder,"chat-model-options.json");DateTime stamp=DateTime.UtcNow.AddMinutes(-3);File.SetLastWriteTimeUtc(checkpoint,stamp);chat.SetDraft("typing");
            Check(Math.Abs((File.GetLastWriteTimeUtc(checkpoint)-stamp).TotalSeconds)<1,"Typing does not rewrite unchanged model preferences");
            chat.SetOptions("gpt-6.1-sol","ultra");Check(CodexPromptPreferences.Read(chatFolder).effort=="ultra","Changing reasoning effort syncs immediately without sending chat");
        }
        Check(CodexPromptPreferences.Read(chatFolder).effort=="ultra","Hidden or closed chat retains its last selected strength");
        int beforeBatch=Events().Count(x=>Json.Str(x,"method")=="turn/start"),legacyCalls=0;
        var references=new[]{new ReferenceInput{Name="reference.png",DataUrl=image,MentionId=7,Role="auto",Source="upload",Note=""}};
        var batch=await GenerationPromptBatch.Prepare(planner,options,"codex","鸡肉太焦了，希望嫩一点 @参考图7",image,references,false,false,4,null,text=>{legacyCalls++;return Task.FromResult("wrong legacy rewrite");},CancellationToken.None);
        Check(batch.Prompts.Length==4 && batch.Prompts.Distinct().Count()==1 && Events().Count(x=>Json.Str(x,"method")=="turn/start")==beforeBatch+1 && legacyCalls==0,"A four-image batch understands once, then reuses one final prompt without a second language-model pass");
        Check(batch.Prompts.All(x=>x.StartsWith("仅修改蒙版选区内") && x.Contains("图片2（参考图7）") && x.Contains("嫩滑")),"Final generation prompts retain the protected selection and exact reference mapping");
        var emptySelection=await GenerationPromptBatch.Prepare(planner,null,"direct","",image,new ReferenceInput[0],false,false,1,null,null,CancellationToken.None,true,true,image,image);
        Check(emptySelection.Prompts[0].StartsWith("空提示词生成式填充：") && emptySelection.Prompts[0].Contains("不要求保留选区内原内容") && emptySelection.Prompts[0].Contains("禁止原样返回、照搬原图或只做轻微调色") && emptySelection.Prompts[0].Contains("图片2是本次 Photoshop 整张画布") && emptySelection.Prompts[0].Contains("图片3是从图片1选区附近"),"Empty direct selection generation requires a real context-aware redraw with both context images mapped");
        int beforeContext=Events().Count(x=>Json.Str(x,"method")=="turn/start");
        var smartSelection=await GenerationPromptBatch.Prepare(planner,options,"codex","",image,new ReferenceInput[0],false,false,1,null,null,CancellationToken.None,true,true,image,image);
        var contextTurn=Events().Where(x=>Json.Str(x,"method")=="turn/start").Skip(beforeContext).Single();var contextInputs=Json.Array(CodexRpc.GetObject(contextTurn,"parameters"),"input").OfType<Dictionary<string,object>>().ToArray();
        var contextLabels=contextInputs.Where(x=>Json.Str(x,"type")=="text").Select(x=>Json.Str(x,"text")).ToArray();
        Check(contextLabels.Any(x=>x.Contains("图片2：当前 Photoshop 整张画面")) && contextLabels.Any(x=>x.Contains("图片3：从当前画面选区附近")) && contextInputs.Count(x=>Json.Str(x,"type")=="localImage")==3,"Codex selection planning receives the full canvas and detail crop with correct internal numbering");
        Check(smartSelection.Prompts[0].StartsWith("空提示词生成式填充：") && smartSelection.Prompts[0].Contains("不得原样保留空白或原图内容"),"Smart mode retains the redraw requirement after Codex writes its prompt");
        beforeBatch=Events().Length;
        var direct=await GenerationPromptBatch.Prepare(planner,null,"direct","已在对话中确认的正式提示词",image,new ReferenceInput[0],true,false,2,null,null,CancellationToken.None);
        Check(Events().Length==beforeBatch && direct.Understanding==null && direct.Prompts.All(x=>x.Contains("已在对话中确认的正式提示词") && x.StartsWith("编辑范围为整张底图")),"Direct chat generation preserves its finished prompt and never invokes Codex again");
        var steel=await GenerationPromptBatch.Prepare(planner,options,"codex","重新打光",image,new ReferenceInput[0],true,false,4,new StainlessWorkflow("重新打光"),null,CancellationToken.None);
        Check(steel.Prompts.Distinct().Count()==4 && steel.Prompts.All(x=>x.Contains("结合底图理解后的用户补充要求") && x.Contains("嫩滑") && x.Contains("重新打光")),"Stainless generation retains four distinct skill variants and incorporates the interpreted supplement");
        bool blocked=false;try{await GenerationPromptBatch.Prepare(planner,options,"codex","[empty]",image,new ReferenceInput[0],true,false,4,null,null,CancellationToken.None);}catch{blocked=true;}
        Check(blocked,"An understanding failure cannot produce a batch or silently fall back to direct generation");
        Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");
    }
    static void Main(string[] args){try{Run(args).GetAwaiter().GetResult();}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}finally{Environment.SetEnvironmentVariable("PSAIFILL_PROMPT_TEST_LOG",null);}}
}
