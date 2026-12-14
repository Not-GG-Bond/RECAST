using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using PSAICanvas;

// Isolated profile and fake planner/host; never creates a window handle or calls PS/API.
class CreationWorkflowTests {
    static int passes;
    static BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);passes++;}
    static object Get(object instance,string name){return instance.GetType().GetField(name,flags).GetValue(instance);}
    static void Set(object instance,string name,object value){instance.GetType().GetField(name,flags).SetValue(instance,value);}
    static async Task<object> Call(object instance,string name,params object[] args){
        object raw;try{raw=instance.GetType().GetMethod(name,flags).Invoke(instance,args);}catch(TargetInvocationException e){throw e.InnerException;}
        var task=(Task)raw;await task;var prop=task.GetType().GetProperty("Result");return prop==null?null:prop.GetValue(task,null);
    }
    static async Task Reject(Func<Task> action,string label){bool failed=false;try{await action();}catch(Exception){failed=true;}Check(failed,label);}
    static string Pixel(Color color){using(var b=new Bitmap(8,8))using(var g=Graphics.FromImage(b))using(var s=new MemoryStream()){g.Clear(color);b.Save(s,System.Drawing.Imaging.ImageFormat.Png);return "data:image/png;base64,"+Convert.ToBase64String(s.ToArray());}}
    [STAThread]static void Main(string[] args){try{Run(Path.GetFullPath(args[0])).GetAwaiter().GetResult();Console.WriteLine("RESULT: "+passes+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
    static async Task Run(string root){
        Directory.CreateDirectory(root);string image=Pixel(Color.Red);
        foreach(string command in new[]{"结合1和3生成","按 2 生成","生成三张","按这个做三张","请生成两张"})Check(CreationProject.Intent(command).generate,"Explicit generation: "+command);
        foreach(string command in new[]{"不要生成","能生成三张吗？","先讨论生成方向","如果生成会怎样","品牌建议是红色","他说“生成”","先不按2改","2","按2改","结合1和3"})Check(!CreationProject.Intent(command).generate,"Discussion never generates: "+command);
        Check(CreationProject.Intent("生成三张").count==3 && CreationProject.Intent("按这个做三张").count==3,"Chinese count parsed");
        Check(CreationProject.Intent("生成并自动回填PS").autoFill,"Auto-fill only when explicit");
        await Reject(()=>Task.Run(()=>CreationProject.Intent("生成五张")),"Unsupported batch rejected");
        var p=new CreationProject();p.rules="品牌：红色；整页棚拍";p.Scene.prompt="方案一";
        p.Scene.versions.Add(new CreationVersion{id="v1",prompt="方案一",feedback="1：左光",suggestions=new[]{"左光","减道具","拉近"}});
        p.Scene.versions.Add(new CreationVersion{id="v2",prompt="方案二",suggestions=new string[0]});
        p.SelectVersion("v1");p.ValidateSuggestion("结合1和3");Check(p.Scene.prompt=="方案一","Old version restores its own plan and suggestions");
        p.Scene.prompt="尚未生成的新讨论";Check(p.Scene.versions[0].prompt=="方案一","Pending discussion does not mutate version plan");p.SelectVersion("v2");
        await Reject(()=>Task.Run(()=>p.ValidateSuggestion("按2改")),"New version rejects old suggestions");
        var store=new CreationStore(root);store.Save("roundtrip",p);var restored=store.Load("roundtrip");Check(restored.scenes.Count==1 && restored.current==p.current && restored.Scene.versions.Count==2,"Serialization has no constructor-added phantom scene");
        restored.Next();Check(restored.rules==p.rules && restored.Scene.references.Length==0 && restored.Scene.versions.Count==0 && restored.Scene.context.Count==0 && restored.Scene.captureFile==null,"Next retains project rules but clears image-local state");
        await Reject(()=>Task.Run(()=>restored.ValidateSuggestion("结合1和3")),"Next scene rejects previous suggestion numbers");
        var preview=new FillResult{Pending=false,Meta=new Dictionary<string,object>{{"creationId","scene"}}};Check(!PendingPlacement.Loaded(preview),"Saved creation preview is not an auto-loaded PS result");preview.Meta["creationFilled"]=true;Check(PendingPlacement.Loaded(preview),"Explicitly filled result is loaded");

        int generations=0,fills=0,reviews=0;bool failFill=false,failGenerate=false,failCapture=false;Dictionary<string,object> lastRequest=null;var records=new List<object>();Action<string> afterHost=null;
        var meta=new Dictionary<string,object>{{"docId",7},{"docName","original.psd"},{"docWidth",8},{"docHeight",8},{"pixelWidth",8},{"pixelHeight",8},{"bounds",new object[]{0,0,8,8}}};
        var capture=new Dictionary<string,object>{{"image",image},{"meta",meta}};
        Func<string,Dictionary<string,object>,Task<object>> host=(action,data)=>{
            object value=true;
            if(action=="configuration")value=new{channel="fixture",model="fixture",count=1};
            if(action=="capture" || action=="visual"){if(failCapture)throw new Exception("fixture PS unavailable");value=capture;}
            if(action=="generate"){
                generations++;lastRequest=data;
                if(failGenerate)throw new Exception("fixture cancelled");
                int count=data["count"]==null?1:Convert.ToInt32(data["count"]);
                for(int i=0;i<count;i++)records.Add(new{id="r"+(records.Count+1),image=image,filled=false,parentVersion=Json.Str(data,"versionId"),prompt=Json.Str(data,"prompt"),requestId=Json.Str(data,"requestId"),captureFile=Json.Str(data,"captureFile")});
            }
            if(action=="results")value=records.ToArray();
            if(action=="fill"){if(failFill)throw new Exception("fixture deleted layer");fills++;value=new{filled=true,image=image};}
            if(afterHost!=null)afterHost(action);return Task.FromResult(value);
        };
        using(var w=new CodexChatWindow(Path.Combine(root,"window"),null,null,null,null,null,null,host)){
            var session=(CodexChatSession)Get(w,"session");Set(session,"models",new object[]{new Dictionary<string,object>{{"model","fixture"},{"defaultReasoningEffort","medium"},{"supportedReasoningEfforts",new object[]{new Dictionary<string,object>{{"reasoningEffort","medium"}}}}}});
            Func<string,bool,string,Task<Dictionary<string,object>>> think=(text,review,actual)=>{
                if(review){Check(actual==image,"Reviewer receives actual fill snapshot");reviews++;}
                return Task.FromResult(new Dictionary<string,object>{{"reply","根据画面讨论方向"},{"prompt","方案："+text},{"suggestions",new object[]{"左侧反光收窄","保留锅盖轮廓","减少右侧道具"}}});
            };
            Set(w,"creationThinkOverride",think);
            Func<string,Task> send=text=>Call(w,"CreationSend",new Dictionary<string,object>{{"text",text},{"model","fixture"},{"effort","medium"}});
            await send("先讨论棚拍方向");Check(generations==0,"Discussion calls no generation host");
            failCapture=true;await Reject(()=>send("生成三张"),"Unavailable PS snapshot stops generation");failCapture=false;
            await Call(w,"CreationCommand","creation-capture",new Dictionary<string,object>{{"kind","selection"}});
            await send("生成三张");var current=(CreationProject)Get(w,"creationProject");
            Check(generations==1 && Convert.ToInt32(lastRequest["count"])==3 && current.Scene.versions.Count==3,"One request forwards real batch count and saves three previews");
            Check(fills==0 && reviews==0 && current.Scene.selectedVersion=="r3","Generation does not auto-fill or pretend to review");
            Check(Json.Str((Dictionary<string,object>)((Dictionary<string,object>)lastRequest["capture"])["meta"],"docName")=="original.psd","Original target preserved in generation payload");
            await Call(w,"CreationCommand","creation-fill",new Dictionary<string,object>{{"versionId","r1"}});Check(reviews==1 && current.Scene.feedbackVersion=="r1","Actual review scoped to selected filled version");
            await send("结合1和3生成");Check(Json.Str(lastRequest,"versionId")=="r1" && current.Scene.versions.Last().parentVersion=="r1" && current.Scene.selectedVersion=="r4","Follow-up edits exact parent and selects newly generated version");
            await Reject(()=>send("按2改"),"Fresh output cannot inherit parent suggestion numbers");
            failFill=true;int before=reviews;await Reject(()=>Call(w,"CreationCommand","creation-fill",new Dictionary<string,object>{{"versionId","r4"}}),"Missing/deleted target layer never reports successful fill");Check(reviews==before && !(bool)Get(w,"creationBusy"),"Failed fill does not call visual review and unlocks");failFill=false;
            failGenerate=true;await Reject(()=>send("生成"),"Generation failure surfaces");Check(current.Scene.versions.Count==4 && !(bool)Get(w,"creationBusy"),"Failure preserves prior previews and releases busy lock");failGenerate=false;
            foreach(string phase in new[]{"generate","results"}){
                int oldFills=fills,oldReviews=reviews,oldResults=current.Scene.versions.Count;
                afterHost=action=>{if(action==phase)((System.Threading.CancellationTokenSource)Get(w,"creationCancellation")).Cancel();};
                await Reject(()=>send("生成并自动回填PS"),"Stop at "+phase+" boundary aborts automatic fill");
                Check(fills==oldFills && reviews==oldReviews && current.Scene.versions.Count>oldResults && !(bool)Get(w,"creationBusy"),"Stop preserves completed results without fill/review and releases lock at "+phase);
                afterHost=null;
            }
            int beforeStopReview=reviews;
            afterHost=action=>{if(action=="fill")((System.Threading.CancellationTokenSource)Get(w,"creationResultCancellation")).Cancel();};
            string stoppedVersion=current.Scene.versions.Last().id;
            await Reject(()=>Call(w,"CreationCommand","creation-fill",new Dictionary<string,object>{{"versionId",stoppedVersion}}),"Stop after placement prevents a new review call");
            Check(current.Scene.versions.Last().filled && reviews==beforeStopReview,"Already completed placement remains accurately recorded after stop");afterHost=null;
            await Call(w,"CreationCommand","creation-next",new Dictionary<string,object>());await Reject(()=>send("结合1和3"),"Next command rejects previous scene feedback");
            Check(!w.IsHandleCreated,"Host workflow tests never open/activate a window");
        }
        // Exercise exact instance method with default outputs and custom output folder.
        var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));Set(bar,"folder",root);Directory.CreateDirectory(Path.Combine(root,"outputs"));Directory.CreateDirectory(Path.Combine(root,"custom"));
        foreach(bool custom in new[]{false,true}){
            var result=new FillResult{Id="path",File=custom?"custom.png":"default.png",Meta=new Dictionary<string,object>{{"bounds",new object[]{0,0,8,8}}}};
            ResultStorage.SavePng(Path.Combine(root,"outputs"),custom?Path.Combine(root,"custom"):Path.Combine(root,"outputs"),result,Convert.FromBase64String(image.Split(',')[1]));
            var encoded=(string)typeof(FillBar).GetMethod("CreationEditBase",flags).Invoke(bar,new object[]{result,capture});Check(ApiClient.ValidateReferenceImage(encoded)>0,(custom?"Custom":"Default")+" output path supports continued edits");
        }
    }
}
