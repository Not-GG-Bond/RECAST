using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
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
        var resized=Result("resized",1700);var changed=Doc(1700);changed["docWidth"]=2800;
        Check(PendingPlacement.Reconcile(new[]{resized},new[]{changed},"session-A")==1 && !resized.Pending && Json.Str(resized.Meta,"placementState")=="size-changed","a changed canvas stops placement instead of looping");
        Check(PendingPlacement.Reconcile(new[]{resized},documents,"session-A")==0 && !resized.Pending && !PendingPlacement.Loaded(resized),"restoring dimensions never reactivates a stopped result");
        var broken=Result("broken",1700);broken.Meta.Remove("docHeight");
        Check(PendingPlacement.Reconcile(new[]{broken,open},documents,"session-A")==1 && !broken.Pending && !PendingPlacement.Loaded(broken) && open.Pending,"a partial dimension pair is isolated");
        var old=Enumerable.Range(1,21).Select(i=>Result("group-"+i,1700,false)).ToArray();old[20].Created=null;
        var gallery=new VariantGallery(folder);var page=gallery.Build(old,"group-1");
        Check(page.batchId=="group-1" && page.batches.Length==20 && page.items.Length==1 && Json.Encode(page.batches).Contains("group-1\""),"requested old group remains accessible with a missing date elsewhere");
        Check(Json.Encode(page.batches).Contains("时间未知"),"missing creation time is labeled without guessing a date");
        Check(gallery.Build(old,"absent").items.Length==0 && gallery.Build(old).batchId=="group-21","unknown IDs cannot load unrelated images");
        foreach(var item in results)using(var image=new Bitmap(32,32))image.Save(Path.Combine(folder,"outputs",item.File));
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(FillBar).GetMethod("LoadData",flags).Invoke(bar,null);
            var group=Result("closed",1681);var other=Result("open",1700);
            typeof(FillBar).GetField("results",flags).SetValue(bar,new List<FillResult>{other,group});
            typeof(FillBar).GetProperty("currentBatchId",flags).SetValue(bar,"closed",null);
            var request=typeof(FillBar).GetMethod("RequestPlacement",flags);
            var queue=Get(bar,"placementPolling");var includes=queue.GetType().GetMethod("Includes");
            Check(!(bool)request.Invoke(bar,new object[]{"expired",true}) && other.Pending && group.Pending,"a stale stop command cannot stop another group");
            request.Invoke(bar,new object[]{"closed",false});request.Invoke(bar,new object[]{"closed",false});
            Check((bool)includes.Invoke(queue,new object[]{group.Id}) && !(bool)includes.Invoke(queue,new object[]{other.Id}),"retry targets the named group, even if another group precedes it");
            request.Invoke(bar,new object[]{"open",false});
            Check((bool)includes.Invoke(queue,new object[]{group.Id}) && (bool)includes.Invoke(queue,new object[]{other.Id}),"manual retries on two batches are retained");
            var store=Get(bar,"historyFile");var writer=store.GetType().GetField("write",flags);var original=writer.GetValue(store);
            writer.SetValue(store,(Action<string,string>)((path,text)=>{throw new IOException("disk full");}));
            bool signaled=false;
            try{request.Invoke(bar,new object[]{"open",true});}catch(TargetInvocationException error){signaled=error.InnerException is IOException;}
            finally{writer.SetValue(store,original);}
            Check(signaled && other.Pending && other.Selected && !PendingPlacement.Detached(other) && (bool)includes.Invoke(queue,new object[]{other.Id}),"failed stop restores selection, pending state and retry intent");
            Check((bool)request.Invoke(bar,new object[]{"open",true}) && !other.Pending && PendingPlacement.Detached(other) && group.Pending && (bool)includes.Invoke(queue,new object[]{group.Id}),"stopping one group leaves the other retry intact");
            typeof(FillBar).GetMethod("TryPlace",flags).Invoke(bar,null); // no attached PS window
            var polling=Get(bar,"placementPolling");
            var requested=polling.GetType().GetProperty("Requested");
            Check((bool)requested.GetValue(polling,null) && (string)Get(bar,"stage")=="waiting" && group.Pending,"repeated manual retry survives an unsafe tick without touching Photoshop");
            typeof(FillBar).GetMethod("ReconcilePending",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,new object[]{new Dictionary<string,object>[0],"session-A"});
            Check(!(bool)requested.GetValue(polling,null),"closing the original clears the retry before unrelated work arrives");
            Check((string)Get(bar,"stage")=="saved" && ((string)Get(bar,"phase")).Contains("已停止回填"),"the actual taskbar leaves waiting and shows saved instead of falsely reporting loaded");
            Check(File.Exists(Path.Combine(folder,"outputs","closed.png")) && File.ReadAllText(Path.Combine(folder,"results.json")).Contains("document-closed"),"the stopped state is persisted while the original generated PNG is retained");
        }
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            typeof(FillBar).GetMethod("LoadData",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,null);
            var reopened=(List<FillResult>)Get(bar,"results");
            Check((string)Get(bar,"stage")=="idle" && reopened.Count==2 && reopened.All(r=>!r.Pending && PendingPlacement.Detached(r)),"reopening the plugin stays idle with both stopped groups intact");
        }
        string mixed=Path.Combine(folder,"mixed");Directory.CreateDirectory(Path.Combine(mixed,"outputs"));
        Environment.SetEnvironmentVariable("RECAST_DATA_DIR",mixed);
        var partial=Result("partial",1700);partial.Meta.Remove("docHeight");
        var valid=Result("valid",1700);var repeat=Result("repeat",1700);var paused=Result("paused",1700);
        PendingPlacement.Stop(paused,PendingPlacement.RetryPaused);
        foreach(var item in new[]{partial,valid,repeat,paused})File.Copy(Path.Combine(folder,"outputs","open.png"),Path.Combine(mixed,"outputs",item.File));
        File.WriteAllText(Path.Combine(mixed,"results.json"),Json.Encode(new[]{partial,valid,repeat,repeat,paused}));
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(FillBar).GetMethod("LoadData",flags).Invoke(bar,null);
            var rows=(List<FillResult>)Get(bar,"results");
            Check(rows.Count==4 && rows.Single(r=>r.Pending).Id==valid.Id && rows.Where(r=>r.Id==repeat.Id || r.Id==partial.Id).All(r=>Json.Str(r.Meta,"placementState")=="needs-review"),"malformed and duplicate rows cannot replay or stall another result on restart");
            var item=rows.Single(r=>r.Id==paused.Id);
            Check(PendingPlacement.Paused(item) && !PendingPlacement.Loaded(item),"a paused result survives a restart without counting as a loaded image");
            var request=typeof(FillBar).GetMethod("RequestPlacement",flags);
            var store=Get(bar,"historyFile");var writer=store.GetType().GetField("write",flags);var original=writer.GetValue(store);
            writer.SetValue(store,(Action<string,string>)((path,text)=>{throw new IOException("disk full");}));
            bool signaled=false;
            try{request.Invoke(bar,new object[]{paused.Id,false});}catch(TargetInvocationException error){signaled=error.InnerException is IOException;}
            finally{writer.SetValue(store,original);}
            var queue=Get(bar,"placementPolling");var includes=queue.GetType().GetMethod("Includes");
            Check(signaled && PendingPlacement.Paused(item) && !(bool)includes.Invoke(queue,new object[]{item.Id}),"failed retry persists no false intent and keeps the result paused");
            Check((bool)request.Invoke(bar,new object[]{paused.Id,false}) && item.Pending && !PendingPlacement.Detached(item) && (bool)includes.Invoke(queue,new object[]{item.Id}),"retry after a write failure reuses the correct result");
        }
        string missing=Path.Combine(folder,"missing");Directory.CreateDirectory(Path.Combine(missing,"outputs"));
        Environment.SetEnvironmentVariable("RECAST_DATA_DIR",missing);
        File.WriteAllText(Path.Combine(missing,"results.json"),Json.Encode(new[]{Result("absent",1890)}));
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            typeof(FillBar).GetMethod("LoadData",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,null);
            Check(((List<FillResult>)Get(bar,"unavailableResults")).Count==1 && !((List<FillResult>)Get(bar,"results")).Any(),"missing file never joins placement or switching");
        }
        File.Copy(Path.Combine(folder,"outputs","closed.png"),Path.Combine(missing,"outputs","absent.png"));
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            typeof(FillBar).GetMethod("LoadData",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,null);
            var returned=((List<FillResult>)Get(bar,"results")).Single();
            Check(!returned.Pending && Json.Str(returned.Meta,"placementState")=="needs-review","returning a missing file cannot silently resume a stale placement after restart");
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
        Environment.SetEnvironmentVariable("RECAST_DATA_DIR",folder);
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            var save=typeof(FillBar).GetMethod("SaveReferences",flags);var read=typeof(FillBar).GetMethod("LoadReferences",flags);
            var gate=new TaskCompletionSource<bool>();typeof(FillBar).GetField("referenceIO",flags).SetValue(bar,gate.Task);
            var import=(Task)save.Invoke(bar,new object[]{new Dictionary<string,object>{{"references",refs}}});
            var beforeClear=(Task<object[]>)read.Invoke(bar,null);
            var clear=(Task)save.Invoke(bar,new object[]{new Dictionary<string,object>{{"references",new object[0]}}});
            var afterClear=(Task<object[]>)read.Invoke(bar,null);
            Check(!import.IsCompleted && !beforeClear.IsCompleted && !clear.IsCompleted && !afterClear.IsCompleted,"a blocked disk operation does not block the UI or let a newer write pass");
            gate.SetResult(true);Task.WaitAll(import,clear,beforeClear,afterClear);
            Check(beforeClear.Result.Length==2 && afterClear.Result.Length==0,"rapid import, reload, clear and reload are serialized without resurrecting images");
            var failed=(Task)save.Invoke(bar,new object[]{new Dictionary<string,object>{{"references",new object[]{null}}}});
            try{failed.Wait();}catch(AggregateException){}
            var next=(Task)save.Invoke(bar,new object[]{new Dictionary<string,object>{{"references",refs}}});next.Wait();
            Check(failed.IsFaulted && ReferenceDraft.Load(folder).Length==2,"a failed draft does not poison later writes");
        }
        ReferenceDraft.Save(folder,new Dictionary<string,object>{{"references",new object[0]}});Check(ReferenceDraft.Load(folder).Length==0,"removing all reference images persists an empty draft");
    }catch(Exception ex){Console.WriteLine("FAIL: "+(ex.InnerException??ex));Environment.ExitCode=1;}}
}
