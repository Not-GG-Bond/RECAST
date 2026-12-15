using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using PSAICanvas;
class PendingPlacementTests {
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static FillResult Result(string id,int doc,bool pending=true,string session="") {
        var result=new FillResult{Id=id,File=id+".png",Pending=pending,Selected=true,Created="2026-10-27T10:00:00",Meta=new Dictionary<string,object>{{"docId",doc},{"docName","4.psd"},{"docWidth",2752},{"docHeight",1536},{"batchId",id}}};
        if(session.Length>0)result.Meta["photoshopSession"]=session;return result;
    }
    static Dictionary<string,object> Doc(int id,string name="4.psd",bool active=false){return new Dictionary<string,object>{{"docId",id},{"docName",name},{"active",active},{"docWidth",2752},{"docHeight",1536}};}
    static object Get(FillBar bar,string field){return typeof(FillBar).GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(bar);}
    [STAThread]static void Main(string[] args){try{
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);Directory.CreateDirectory(Path.Combine(folder,"outputs"));Environment.SetEnvironmentVariable("RECAST_DATA_DIR",folder);Environment.SetEnvironmentVariable("RECAST_STARTUP_MODE","bridge");
        FillResult closed=Result("closed",1681),open=Result("open",1700),renamed=Result("renamed",1800),loaded=Result("loaded",1900,false);
        var results=new List<FillResult>{closed,open,renamed,loaded};
        var documents=new[]{Doc(1700,active:false),Doc(1800,"renamed.psd",true),Doc(2000,"4.psd",true)};
        int changes=PendingPlacement.Reconcile(results,documents,"session-A");
        Check(changes==2 && !closed.Pending && !closed.Selected && PendingPlacement.Detached(closed),"a closed original stops waiting even when another same-named document is open");
        Check(open.Pending && Json.Str(renamed.Meta,"docName")=="renamed.psd" && renamed.Pending,"an inactive original stays queued and Save As preserves the document identity");
        Check(!loaded.Pending && PendingPlacement.Loaded(loaded),"already loaded history is unaffected by document closure");
        Check(PendingPlacement.Reconcile(results,documents,"session-A")==0 && PendingPlacement.Reconcile(new[]{closed},new[]{Doc(1681)},"session-A")==0 && !closed.Pending,"stopped work never resumes on reopen, repeated polling or reused legacy IDs");
        var reused=Result("reused",1700,true,"old-session");PendingPlacement.Reconcile(new[]{reused},documents,"new-session");
        Check(PendingPlacement.Detached(reused),"a Photoshop restart cannot place a new result into a recycled document ID");
        bool rejected=false;try{PendingPlacement.Reconcile(new[]{open},null,"session-A");}catch(ArgumentNullException){rejected=true;}
        Check(rejected && open.Pending,"an unavailable snapshot is never treated as an authoritative empty document list");
        var allClosed=Result("all-closed",1681);PendingPlacement.Reconcile(new[]{allClosed},new Dictionary<string,object>[0],"session-A");Check(PendingPlacement.Detached(allClosed),"closing the last document clears its automatic placement queue");
        foreach(var item in results)using(var image=new Bitmap(32,32))image.Save(Path.Combine(folder,"outputs",item.File));
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(FillBar).GetMethod("LoadData",flags).Invoke(bar,null);
            typeof(FillBar).GetField("results",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(bar,new List<FillResult>{Result("closed",1681)});
            var request=typeof(FillBar).GetMethod("RequestPlacement",flags);
            request.Invoke(bar,null);request.Invoke(bar,null);
            typeof(FillBar).GetMethod("TryPlace",flags).Invoke(bar,null); // no attached PS window
            var polling=Get(bar,"placementPolling");
            var requested=polling.GetType().GetProperty("Requested");
            Check((bool)requested.GetValue(polling,null) && (string)Get(bar,"stage")=="waiting" && ((List<FillResult>)Get(bar,"results"))[0].Pending,"repeated manual retry survives an unsafe tick without touching Photoshop");
            typeof(FillBar).GetMethod("ReconcilePending",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,new object[]{new Dictionary<string,object>[0],"session-A"});
            Check(!(bool)requested.GetValue(polling,null),"closing the original clears the retry before unrelated work arrives");
            Check((string)Get(bar,"stage")=="saved" && ((string)Get(bar,"phase")).Contains("已停止回填"),"the actual taskbar leaves waiting and shows saved instead of falsely reporting loaded");
            Check(File.Exists(Path.Combine(folder,"outputs","closed.png")) && File.ReadAllText(Path.Combine(folder,"results.json")).Contains("document-closed"),"the stopped state is persisted while the original generated PNG is retained");
        }
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            typeof(FillBar).GetMethod("LoadData",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,null);
            Check((string)Get(bar,"stage")=="saved" && !((List<FillResult>)Get(bar,"results")).Any(r=>r.Pending),"reopening the plugin cannot resurrect a stopped placement");
        }
        var view=new VariantGallery(Path.Combine(folder,"outputs")).Build(new[]{closed});var thumbnail=Json.Object(Json.Encode(view.items[0]));
        Check(Json.Bool(thumbnail,"unavailable")&&!Json.Bool(thumbnail,"selected")&&!PendingPlacement.Loaded(closed),"a saved-only result is unavailable for switching and does not count as loaded");
        string imageUrl;using(var bitmap=new Bitmap(96,64))using(var stream=new MemoryStream()){bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);imageUrl=ApiClient.DataUrl(stream.ToArray());}
        var refs=new object[]{new Dictionary<string,object>{{"name","first"},{"dataUrl",imageUrl},{"role","auto"},{"mentionId",3}},new Dictionary<string,object>{{"name","second"},{"dataUrl",imageUrl},{"role","auto"},{"mentionId",8}}};
        ReferenceDraft.Save(folder,new Dictionary<string,object>{{"references",refs}});var restored=ReferenceDraft.Load(folder).Select(x=>Json.Object(Json.Encode(x))).ToArray();
        Check(restored.Length==2 && Json.Str(restored[0],"dataUrl")==imageUrl && Convert.ToInt32(restored[1]["mentionId"])==8 && Convert.ToInt32(restored[0]["width"])==96,"taskbar reference checkpoints restore exact pixels, order, dimensions and stable mention IDs");
        string before=File.ReadAllText(Path.Combine(folder,"references.json"));bool invalid=false;
        try{ReferenceDraft.Save(folder,new Dictionary<string,object>{{"references",new object[]{new Dictionary<string,object>{{"dataUrl","data:text/plain;base64,AAAA"}}}}});}catch{invalid=true;}
        Check(invalid && File.ReadAllText(Path.Combine(folder,"references.json"))==before,"an invalid attachment cannot replace the previous saved reference draft");
        ReferenceDraft.Save(folder,new Dictionary<string,object>{{"references",new object[0]}});Check(ReferenceDraft.Load(folder).Length==0,"removing all reference images persists an empty draft");
    }catch(Exception ex){Console.WriteLine("FAIL: "+(ex.InnerException??ex));Environment.ExitCode=1;}}
}
