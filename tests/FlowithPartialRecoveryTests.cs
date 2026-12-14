using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class FlowithPartialRecoveryTests {
    static int checks,queries;
    static string root,marker,mode;
    static readonly string canvas="8a299634-7254-4efa-bb67-dd0c4c4e74ab",account="1323a42a-e02a-4fef-b91b-d75da3a86c80";
    static readonly Dictionary<string,int> saves=new Dictionary<string,int>();
    static readonly List<string> calls=new List<string>();
    static CancellationTokenSource cancel;
    static bool thirdFinished;
    static string Image(int slot){using(var bitmap=new System.Drawing.Bitmap(2,2)){using(var graphics=System.Drawing.Graphics.FromImage(bitmap))graphics.Clear(System.Drawing.Color.FromArgb(slot*60,20,30));using(var bytes=new MemoryStream()){bitmap.Save(bytes,System.Drawing.Imaging.ImageFormat.Png);return ApiClient.DataUrl(bytes.ToArray());}}}
    static void Check(bool value,string label){if(!value)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static void Fails(Action action,string label){try{action();}catch(OperationCanceledException){throw;}catch{Check(true,label);return;}throw new Exception("Expected failure: "+label);}
    static string Arg(IList<string> args,string key){return args[args.IndexOf(key)+1];}
    static string FileFor(FlowithJob job){return Path.Combine(root,"flowith-jobs",job.requestId,"job.json");}
    static void Write(FlowithJob job){File.WriteAllText(FileFor(job),Json.Encode(job));}
    static FlowithJob Existing(FlowithJobs store,bool ack=false){
        var delivery=new Dictionary<string,object>{{"batchId",Guid.NewGuid().ToString("N")},{"count",3},{"index",1},{"meta",new{docId=47,layerId=12,bounds=new[]{7,9,107,209},creationId="scene-a",creationRequestId="original"}}};
        var job=store.Create(canvas,3,delivery,account);job.state="running";
        if(ack)job.cardIds=new[]{"card-1","card-2","card-3"};
        marker=job.marker;mode="mixed";thirdFinished=false;saves.Clear();calls.Clear();queries=0;Write(job);return job;
    }
    static string Run(IList<string> args,CancellationToken token){
        calls.Add(args[0]);if(args[0]!="look"&&args[0]!="save")throw new Exception("Forbidden non-recovery operation: "+args[0]);
        Check(Arg(args,"--canvas")==canvas && Arg(args,"--bound-account")==account,"Reads stay bound to the original canvas and account");
        if(args[0]=="look"){
            queries++;
            var cards=new List<object>();
            foreach(int slot in new[]{3,1,2}){
                string title=mode=="unlabelled"?marker:marker+" "+slot;
                if(mode=="wrong-title"&&slot==2)title=marker+" 3";
                string id=mode=="duplicate"&&slot==2?"card-3":"card-"+slot;
                string status=slot==1&&mode!="all-finished"?"failed":slot==3&&mode=="pending"&&!thirdFinished?"running":"finished";
                cards.Add(new{id=id,kind="image",title=title,status=status});
            }
            cards.Add(new{id="unrelated",kind="image",title="different request",status="finished"});
            return Json.Encode(new{cards=cards});
        }
        string card=args[1];if(!saves.ContainsKey(card))saves[card]=0;saves[card]++;
        if(mode=="cancel-download"&&card=="card-3"){cancel.Cancel();token.ThrowIfCancellationRequested();}
        if(mode=="cdn-fail"&&card=="card-2")throw new Exception("Offline simulated CDN failure");
        int source=int.Parse(card.Substring(5));string file=Path.Combine(Arg(args,"--out"),"original.png");
        File.WriteAllBytes(file,Convert.FromBase64String(Image(source).Split(',')[1]));
        return Json.Encode(new{saved=new[]{new{file=file,@ref="@original-"+source}}});
    }
    static int Main(string[] args){try{
        root=args[0];Directory.CreateDirectory(root);FlowithCowork.Runner=Run;var store=new FlowithJobs(root);
        var job=Existing(store);string frozen=Json.Encode(job.delivery);
        var images=store.Recover(job.requestId,CancellationToken.None);var saved=store.Load(job.requestId);
        Check(images.Length==2 && saved.state=="partial-failed","One failed card cannot block the other two archived images");
        Check(saved.cardResults.Single(r=>r.slot==1).status=="failed","Remote terminal failure is durable");
        Check(saves.Keys.OrderBy(s=>s).SequenceEqual(new[]{"card-2","card-3"}),"Only successful original cards are downloaded individually");
        var candidates=FlowithJobs.Candidates(saved,images);
        Check(candidates.Select(c=>c.index).SequenceEqual(new[]{2,3}),"Reordered source cards retain original variant numbers 2 and 3");
        Check(candidates.All(c=>c.image==Image(c.slot)),"Each payload contains pixels from its matching card");
        Check(candidates.All(c=>Json.Encode(c.delivery["meta"])==Json.Encode(job.delivery["meta"]))&&Json.Encode(saved.delivery)==frozen,"Delivery copies preserve frozen document, layer, bounds and original journal");
        Check(candidates.All(c=>Convert.ToInt32(c.delivery["index"])==c.index && Convert.ToInt32(c.delivery["count"])==3),"Partial success does not compress variant count or per-variant delivery");
        var consumers=new List<int>();
        Fails(()=>store.DeliverRecovered(job.requestId,images,CancellationToken.None,c=>{consumers.Add(c.index);if(c.index==2)throw new Exception("simulated local compose failure");return Task.FromResult(0);}).GetAwaiter().GetResult(),"One local delivery error is reported after attempting other successful cards");
        Check(consumers.SequenceEqual(new[]{2,3}),"A local delivery error does not block the next source slot");
        saved=store.Load(job.requestId);
        Check(!saved.cardResults.Single(r=>r.slot==2).delivered && saved.cardResults.Single(r=>r.slot==3).delivered,"Only a durably accepted result is marked delivered");
        Check(saved.cardResults.Single(r=>r.slot==2).deliveryError!=null,"Delivery failure is persisted separately from remote terminal status");
        int readCount=queries,saveCount=saves.Values.Sum();images=new FlowithJobs(root).Recover(job.requestId,CancellationToken.None);
        Check(queries==readCount&&saves.Values.Sum()==saveCount,"Reopening a terminal partial batch reuses files without querying or downloading");
        consumers.Clear();store.DeliverRecovered(job.requestId,images,CancellationToken.None,c=>{consumers.Add(c.index);return Task.FromResult(0);}).GetAwaiter().GetResult();
        Check(consumers.SequenceEqual(new[]{2}),"Retry delivers only the previously unaccepted original slot");
        Check(store.Load(job.requestId).state=="partial-failed","Successful recovery cannot falsely mark a failed sibling delivered");
        Check(FlowithJobs.Candidates(store.Load(job.requestId),images).Length==0,"Repeated recovery does not insert accepted variants again");

        job=Existing(store);images=store.Recover(job.requestId,CancellationToken.None);
        using(cancel=new CancellationTokenSource()){
            try{store.DeliverRecovered(job.requestId,images,cancel.Token,c=>{cancel.Cancel();return Task.FromResult(0);}).GetAwaiter().GetResult();throw new Exception("Expected delivery cancellation");}catch(OperationCanceledException){}
        }
        saved=store.Load(job.requestId);
        Check(saved.state=="recovery-paused"&&saved.cardResults.Single(r=>r.slot==2).delivered&&!saved.cardResults.Single(r=>r.slot==3).delivered,"Cancellation between local deliveries persists pause and keeps accepted slot");
        images=store.Recover(job.requestId,CancellationToken.None);
        Check(FlowithJobs.Candidates(store.Load(job.requestId),images).Single().index==3,"Delivery cancellation resumes only the still-unaccepted source variant");

        job=Existing(store);mode="cancel-download";
        using(cancel=new CancellationTokenSource())try{store.Recover(job.requestId,cancel.Token);throw new Exception("Expected cancellation");}catch(OperationCanceledException){}
        saved=store.Load(job.requestId);
        Check(saved.state=="recovery-paused" && saved.cardResults.Single(r=>r.slot==2).file!=null,"Stop during another download preserves the first archived card and local pause");
        string file2=saved.cardResults.Single(r=>r.slot==2).file;var bytes2=File.ReadAllBytes(file2);mode="mixed";
        images=new FlowithJobs(root).Recover(job.requestId,CancellationToken.None);
        Check(images.Length==2&&saves["card-2"]==1&&saves["card-3"]==2,"Resume downloads only the unfinished original card");
        Check(File.ReadAllBytes(file2).SequenceEqual(bytes2),"Already downloaded pixels are not overwritten on resume");
        Check(store.Load(job.requestId).pausedAt==null,"Completed read clears local pause without claiming remote cancellation");

        job=Existing(store);mode="cdn-fail";images=store.Recover(job.requestId,CancellationToken.None);
        Check(images.Length==1&&FlowithJobs.Candidates(store.Load(job.requestId),images).Single().index==3,"One CDN failure still returns the other completed card in its original slot");
        Check(saves["card-2"]==3&&saves["card-3"]==1,"CDN retries are bounded per card without blocking siblings");
        store.DeliverRecovered(job.requestId,images,CancellationToken.None,c=>Task.FromResult(0)).GetAwaiter().GetResult();
        mode="mixed";images=store.Recover(job.requestId,CancellationToken.None);
        Check(FlowithJobs.Candidates(store.Load(job.requestId),images).Select(c=>c.index).SequenceEqual(new[]{2})&&saves["card-3"]==1,"Later download succeeds without duplicating the already delivered sibling");

        job=Existing(store);mode="pending";images=store.Recover(job.requestId,CancellationToken.None);
        Check(images.Length==1&&store.Load(job.requestId).state=="partial-pending","Finished cards are returned while other cards remain remote-running");
        store.DeliverRecovered(job.requestId,images,CancellationToken.None,c=>Task.FromResult(0)).GetAwaiter().GetResult();
        thirdFinished=true;images=store.Recover(job.requestId,CancellationToken.None);
        Check(FlowithJobs.Candidates(store.Load(job.requestId),images).Single().index==3,"Later finished card retains its original slot and earlier delivery stays accepted");

        foreach(string failure in new[]{"duplicate","wrong-title","unlabelled"}){
            job=Existing(store,true);mode=failure;
            if(failure=="unlabelled"){job.cardIds=new string[0];Write(job);}
            Fails(()=>store.Recover(job.requestId,CancellationToken.None),"Reject ambiguous or inconsistent original ownership: "+failure);
            Check(saves.Count==0,"Ownership rejection happens before any download: "+failure);
        }
        job=Existing(store,true);mode="unlabelled";
        Fails(()=>store.Recover(job.requestId,CancellationToken.None),"Legacy flat card IDs alone cannot prove source slots for unnumbered titles");

        job=Existing(store,true);mode="unlabelled";job.cardIds=new[]{"card-3","card-1","card-2"};
        job.files=new[]{3,1,2}.Select(i=>{string file=Path.Combine(root,"unconfirmed-"+job.requestId+"-"+i+".png");File.WriteAllBytes(file,Convert.FromBase64String(Image(i).Split(',')[1]));return file;}).ToArray();Write(job);
        var unconfirmed=job.files.ToDictionary(f=>f,File.ReadAllBytes);
        Fails(()=>store.Recover(job.requestId,CancellationToken.None),"Unnumbered legacy titles cannot assign already downloaded files to variants");
        saved=store.Load(job.requestId);
        Check(saves.Count==0 && unconfirmed.All(p=>File.ReadAllBytes(p.Key).SequenceEqual(p.Value)),"Uncertain legacy ownership preserves every downloaded file without re-downloading");
        Check(saved.legacyFilesByCardId["card-3"]==job.files[0] && saved.cardResults.All(r=>string.IsNullOrEmpty(r.cardId)),"Uncertain migration persists file-to-card evidence without inventing source slots");

        job=Existing(store,true);job.cardIds=new[]{"card-3","card-1","card-2"};
        job.files=new[]{3,1,2}.Select(i=>{string file=Path.Combine(root,"old-"+job.requestId+"-"+i+".png");File.WriteAllBytes(file,Convert.FromBase64String(Image(i).Split(',')[1]));return file;}).ToArray();Write(job);mode="all-finished";
        images=store.Recover(job.requestId,CancellationToken.None);
        Check(images.Length==3&&queries==1&&saves.Count==0,"Legacy query-ordered IDs/files migrate by a title lookup without re-downloading");
        Check(FlowithJobs.Candidates(store.Load(job.requestId),images).All(c=>c.image==Image(c.slot)),"Reordered legacy files map to original numbered variants, not array positions");
        var old=store.Load(job.requestId);old.cardResults[1].file=old.cardResults[0].file;Write(old);
        Fails(()=>store.Recover(job.requestId,CancellationToken.None),"Two source slots cannot silently share one archived file");
        saved=store.Load(job.requestId);saved.delivery["index"]=2;
        Fails(()=>FlowithJobs.Candidates(saved,images),"Invalid original delivery range cannot target another variant");
        job=Existing(store);job.accountId=null;Write(job);
        Fails(()=>store.Recover(job.requestId,CancellationToken.None),"Missing bound account prevents all recovery reads");
        Check(calls.Count==0,"No fallback account or canvas is used");
        var single=store.Create(canvas,1,new Dictionary<string,object>{{"count",4},{"index",4}},account);
        Check(FlowithJobs.Candidates(single,new[]{Image(1)}).Single().index==4,"Current single-card journals retain their existing global variant index");
        single.state="delivered";
        Check(FlowithJobs.Candidates(single,new[]{Image(1)}).Length==0,"Already delivered single-card journals also skip repeated local delivery");
        Check(!File.ReadAllText(FileFor(job)).Contains("session")&&!File.ReadAllText(FileFor(job)).Contains("token"),"Recovery journal contains no transport credentials");
        Console.WriteLine("PASSED "+checks+"; production recovery and per-slot delivery with isolated files/mock transport; no generation, Photoshop or UI");return 0;
    }catch(Exception error){Console.Error.WriteLine(error);return 1;}finally{FlowithCowork.Runner=null;}}
}
