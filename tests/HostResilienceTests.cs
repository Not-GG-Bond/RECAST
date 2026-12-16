using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PSAICanvas;

// Private profiles, an offscreen window and a local protocol fixture only.
// Never initialize the production host or access Photoshop/user data.
sealed class HostResilienceTests : Form {
    readonly string root,executable;
    int passed,failed;
    static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    protected override bool ShowWithoutActivation {get{return true;}}
    HostResilienceTests(string[] args){root=args[0];executable=args[1];ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Bounds=new Rectangle(-30000,-30000,20,20);Shown+=async delegate{await Run();};}
    void Check(bool condition,string label){if(!condition)throw new Exception(label);passed++;Console.WriteLine("PASS: "+label);}
    async Task Case(string name,Func<Task> action){try{await action();}catch(Exception error){failed++;Console.WriteLine("FAIL: "+name+": "+error);}}
    object Invoke(FillBar bar,string name,params object[] args){try{return typeof(FillBar).GetMethod(name,Flags).Invoke(bar,args);}catch(TargetInvocationException error){throw error.InnerException??error;}}
    string Profile(string name){string folder=Path.Combine(root,name);Directory.CreateDirectory(folder);Environment.SetEnvironmentVariable("RECAST_DATA_DIR",folder);return folder;}
    FillBar Bar(){return new FillBar(new EventWaitHandle(false,EventResetMode.AutoReset));}
    async Task Run(){
        Environment.SetEnvironmentVariable("RECAST_STARTUP_MODE","webview");
        Environment.SetEnvironmentVariable("RECAST_PROPERTIES_PORT","0");
        await Case("expanded composer lifecycle",()=>{
            Profile("expanded-composer");
            using(var bar=Bar()){
                typeof(FillBar).GetField("composerWidth",Flags).SetValue(bar,740);typeof(FillBar).GetField("composerHeight",Flags).SetValue(bar,210);
                typeof(FillBar).GetField("editorExpanded",Flags).SetValue(bar,true);Invoke(bar,"ResizeTaskbar");
                Check(bar.Width>=820 && bar.Height>=620,"expanded editor exposes the larger editing surface");
                var guard=typeof(FillBar).GetField("focusGuard",Flags).GetValue(bar);
                var changed=(Action<bool>)guard.GetType().GetField("FocusChanged",Flags).GetValue(guard);
                typeof(FillBar).GetField("resizing",Flags).SetValue(bar,true);changed(false);
                Check((bool)typeof(FillBar).GetField("editorExpanded",Flags).GetValue(bar),"focus transitions during an active resize preserve the editing surface");
                typeof(FillBar).GetField("resizing",Flags).SetValue(bar,false);changed(false);
                Check(!(bool)typeof(FillBar).GetField("editorExpanded",Flags).GetValue(bar) && bar.Width==740 && bar.Height==210,"leaving the editor restores the user's exact compact width and height");
                Invoke(bar,"CollapseEditor");changed(false);
                Check(bar.Width==740 && bar.Height==210,"duplicate blur events do not change the saved taskbar size or dispose it");
            }
            return Task.FromResult(true);
        });
        await Case("version identity",()=>{
            var assembly=typeof(FillBar).Assembly;
            Check(assembly.GetName().Version.ToString(3)==BuildInfo.Version,"Windows assembly identity matches the displayed plugin version");
            Check(FileVersionInfo.GetVersionInfo(assembly.Location).FileVersion==BuildInfo.Version,"Windows file properties match the distributed version");return Task.FromResult(true);
        });
        await Case("null settings",()=>{
            string folder=Profile("null-settings");File.WriteAllText(Path.Combine(folder,"settings.json"),"null");
            using(var bar=Bar()){Invoke(bar,"LoadData");Check(typeof(FillBar).GetField("settings",Flags).GetValue(bar)!=null,"JSON null settings recover to usable defaults");}return Task.FromResult(true);
        });
        await Case("null history",()=>{
            string folder=Profile("null-history");File.WriteAllText(Path.Combine(folder,"results.json"),"null");
            using(var bar=Bar()){Invoke(bar,"LoadData");Check(((List<FillResult>)typeof(FillBar).GetField("results",Flags).GetValue(bar)).Count==0,"JSON null history does not prevent plugin startup");}return Task.FromResult(true);
        });
        await Case("mixed history",()=>{
            string folder=Profile("mixed-history");Directory.CreateDirectory(Path.Combine(folder,"outputs"));File.WriteAllBytes(Path.Combine(folder,"outputs","kept.png"),new byte[]{1});
            File.WriteAllText(Path.Combine(folder,"results.json"),Json.Encode(new object[]{null,new FillResult{Id="kept",File="kept.png",Created="2026-10-28T00:00:00",Meta=new Dictionary<string,object>{{"docId",1},{"docName","fixture"}}}}));
            using(var bar=Bar()){Invoke(bar,"LoadData");var items=(List<FillResult>)typeof(FillBar).GetField("results",Flags).GetValue(bar);Check(items.Count==1 && items[0].Id=="kept","invalid history rows do not discard intact generated results");}return Task.FromResult(true);
        });
        await Case("cancel composition",async()=>{
            Profile("cancel-composition");using(var bar=Bar())using(var stop=new CancellationTokenSource()){

                var method=typeof(FillBar).GetMethod("ProcessImages",Flags);
                var args=new List<object>{"compose",new[]{"fixture"},"fixture",new GenerationPlan(),null,false,false};
                args.Add(stop.Token);args.Add(false);
                var operation=(Task<ProcessedImages>)method.Invoke(bar,args.ToArray());
                stop.Cancel();await Task.WhenAny(operation,Task.Delay(600));
                bool cancelled=operation.IsCanceled;
                var tasks=(Dictionary<string,TaskCompletionSource<ProcessedImages>>)typeof(FillBar).GetField("normalizers",Flags).GetValue(bar);
                foreach(var item in tasks.Values.ToArray())item.TrySetCanceled();try{await operation;}catch(OperationCanceledException){}

                Check(cancelled,"stop releases a missing image-composition reply immediately");Check(tasks.Count==0,"cancelled composition leaves no stale normalization operation");
            }
        });
        await Case("close composition",async()=>{
            Profile("close-composition");using(var bar=Bar()){
                var method=typeof(FillBar).GetMethod("ProcessImages",Flags);var args=new List<object>{"prepare",new[]{"fixture"},"fixture",new GenerationPlan(),null,false,false};
                args.Add(CancellationToken.None);args.Add(false);
                var operation=(Task<ProcessedImages>)method.Invoke(bar,args.ToArray());
                Invoke(bar,"ReleaseResources");await Task.WhenAny(operation,Task.Delay(600));bool released=operation.IsCompleted;
                var tasks=(Dictionary<string,TaskCompletionSource<ProcessedImages>>)typeof(FillBar).GetField("normalizers",Flags).GetValue(bar);
                foreach(var item in tasks.Values.ToArray())item.TrySetCanceled();try{await operation;}catch(OperationCanceledException){}
                Check(released && operation.IsCanceled && tasks.Count==0,"closing the host releases image waits without a sixty-second delay");
            }
        });
        await Case("composition completion",async()=>{
            Profile("composition-completion");using(var bar=Bar())using(var stop=new CancellationTokenSource()){
                var method=typeof(FillBar).GetMethod("ProcessImages",Flags);
                var tasks=(Dictionary<string,TaskCompletionSource<ProcessedImages>>)typeof(FillBar).GetField("normalizers",Flags).GetValue(bar);
                stop.Cancel();var args=new object[]{"compose",new[]{"fixture"},"fixture",new GenerationPlan(),null,false,false,stop.Token,false};
                try{await (Task<ProcessedImages>)method.Invoke(bar,args);}catch(OperationCanceledException){}
                Check(tasks.Count==0,"an already cancelled operation never queues image work");
                using(var image=new Bitmap(16,16))using(var stream=new MemoryStream()){
                    image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                    args=new object[]{"compose",new[]{ApiClient.DataUrl(stream.ToArray())},null,new GenerationPlan{width=16,height=16,paddedWidth=16,paddedHeight=16},null,false,true,CancellationToken.None,false};
                    var reply=await (Task<ProcessedImages>)method.Invoke(bar,args);
                    Check(reply.Images.Length==1 && reply.Images[0].StartsWith("data:image/png") && tasks.Count==0,"a later image operation still completes normally after cancellation");
                }
            }
        });
        await Case("connection recovery",async()=>{
            string folder=Profile("connection-recovery");File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{executable=executable,messages=new object[0]}));
            using(var session=new CodexChatSession(folder,action=>BeginInvoke(action))){
                typeof(CodexChatSession).GetField("executable",Flags).SetValue(session,Path.Combine(folder,"missing-codex.exe"));
                try{await session.Connect();}catch(Exception){}
                Check(!Json.Bool(Json.Object(Json.Encode(session.View())),"connecting"),"a missing Codex executable does not leave the connecting indicator stuck");
                await session.Reconnect(executable);Check(Json.Bool(Json.Object(Json.Encode(session.View())),"connected"),"selecting a valid Codex executable recovers without restarting the plugin");
            }
        });
        await Case("failed chat draft",async()=>{
            string folder=Profile("failed-chat-draft");File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{executable=executable,messages=new object[0]}));
            using(var session=new CodexChatSession(folder,action=>BeginInvoke(action))){
                await session.Connect();var state=Json.Object(Json.Encode(session.View()));
                var skill=Json.Array(state,"skills").OfType<Dictionary<string,object>>().First(item=>Json.Str(item,"name")=="fixture-style");session.SetSkill(Json.Str(skill,"path"));
                const string text="keep this unsent message";session.SetDraft(text);File.WriteAllText(Path.Combine(folder,"chat-workspace","disable-skill.txt"),"disabled");
                bool rejected=false;try{await session.Send(text,"fixture-model",new object[0]);}catch(Exception){rejected=true;}
                Check(rejected && !session.Busy,"a removed skill refuses the turn and releases chat controls");
                Check(Json.Str(Json.Object(File.ReadAllText(Path.Combine(folder,"chat.json"))),"draft")==text,"failed chat submission preserves the unsent draft on disk");
                File.Delete(Path.Combine(folder,"chat-workspace","disable-skill.txt"));await session.RefreshSkills();session.SetSkill("");
                var delayed=session.Send("reject-late","fixture-model",new object[0]);await Task.Delay(50);session.SetDraft("new draft typed during submission");
                try{await delayed;}catch(Exception){}
                Check(Json.Str(Json.Object(File.ReadAllText(Path.Combine(folder,"chat.json"))),"draft")=="new draft typed during submission","a failed submission cannot overwrite a newer draft");
            }
        });
        await Case("transient atomic-save lock",async()=>{
            string folder=Profile("atomic-save-lock"),path=Path.Combine(folder,"chat.json");
            using(var session=new CodexChatSession(folder,action=>BeginInvoke(action))){
                session.SetDraft("original");
                var reader=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
                var release=Task.Run(()=>{Thread.Sleep(25);reader.Dispose();});
                session.SetDraft("after transient lock");await release;
                Check(Json.Str(Json.Object(File.ReadAllText(path)),"draft")=="after transient lock","brief Windows replacement locks recover without losing the latest draft");
                using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                    bool rejected=false;try{session.SetDraft("pending recovery");}catch(IOException){rejected=true;}
                    Check(rejected && Json.Str(Json.Object(File.ReadAllText(path)),"draft")=="after transient lock","persistent replacement lock reports failure and preserves the complete previous file");
                }
                session.Save();Check(Json.Str(Json.Object(File.ReadAllText(path)),"draft")=="pending recovery","releasing a persistent replacement lock saves the retained in-memory draft");
            }
        });
        foreach(string broken in new[]{"null","{not-json"})await Case("broken skill menu "+broken,async()=>{
            string folder=Profile("broken-skill-menu-"+Guid.NewGuid().ToString("N"));File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{executable=executable,messages=new object[0]}));File.WriteAllText(Path.Combine(folder,"chat-skills.json"),broken);
            using(var session=new CodexChatSession(folder,action=>BeginInvoke(action))){await session.Connect();var state=Json.Object(Json.Encode(session.View()));Check(Json.Array(state,"skills").Length==2 && File.ReadAllText(Path.Combine(folder,"chat-skills.json"))==broken,"Corrupt skill menu cannot prevent chat startup or overwrite the original preference file");}
        });
        Console.WriteLine("RESULT: "+passed+" PASS / "+failed+" FAIL");Environment.ExitCode=failed==0?0:1;Close();
    }
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new HostResilienceTests(args));}
}
