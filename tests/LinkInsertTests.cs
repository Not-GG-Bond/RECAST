using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using PSAICanvas;

// Offline only: verifies LinkInsert geometry, PNG verification and snapshot guards without Photoshop.
class LinkInsertTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static void Reject(Action work,string label){try{work();}catch(Exception){Check(true,label);return;}throw new Exception(label);}
    static bool Near(double a,double b){return Math.Abs(a-b)<=1e-6;}

    static Dictionary<string,object> SampleTarget(){
        return new Dictionary<string,object>{
            {"docId",7},
            {"docName","hero.psb"},
            {"sourceLayerId",18},
            {"sourceLayerName","产品图"},
            {"sourceParents","38/22"},
            {"sourceBoardName","画板 02"},
            {"docWidth",2400.0},
            {"docHeight",3200.0},
            {"sourceDpi",72.0},
            {"sourceDepthKey","BitsPerChannelType.EIGHT"},
            {"sourceColorMode","RGB"},
            {"sourceColorProfile","sRGB IEC61966-2.1"},
            {"bounds",new[]{100.0,200.0,900.0,1200.0}},
            {"boundsSource","artboard"},
            {"captureHistoryId",42}
        };
    }

    static void Main(string[] args){
        string dir=args.Length>0?args[0]:Path.Combine(Path.GetTempPath(),"link-insert-tests-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            const string v21=@"C:\Adobe Apps\Photoshop 2020\Photoshop.exe";
            const string v27=@"C:\Adobe Apps\Photoshop 2026\Photoshop.exe";
            Check(LinkPhotoshopConnection.MatchesServer(v21+" /Automation",v21),"match unquoted COM executable with spaces");
            Check(LinkPhotoshopConnection.MatchesServer("\""+v21.ToUpperInvariant()+"\" /Automation",v21),"match quoted COM executable ignoring case");
            Check(!LinkPhotoshopConnection.MatchesServer(v27+" /Automation",v21),"cannot route an older Photoshop to the other installed version");
            Check(!LinkPhotoshopConnection.MatchesServer(v21+".bak /Automation",v21),"reject a filename with a longer extension");

            // 1. Landscape image (2000x1000) into portrait artboard [100,200,900,1200] (800x1000) -> 800x400 centered at y=[500,900]
            var fit1=FillCapture.FitCenteredBounds(new[]{100.0,200.0,900.0,1200.0},2000,1000);
            Check(Near(fit1[0],100) && Near(fit1[1],500) && Near(fit1[2],900) && Near(fit1[3],900),"landscape image fits portrait target width with centered vertical letterbox");
            Check(Near((fit1[2]-fit1[0])/(fit1[3]-fit1[1]),2.0),"aspect ratio preserved without stretching (landscape)");

            // 2. Portrait image (600x1200) into wide selection [50,40,850,440] (800x400) -> 200x400 centered at x=[350,550]
            var fit2=FillCapture.FitCenteredBounds(new[]{50.0,40.0,850.0,440.0},600,1200);
            Check(Near(fit2[0],350) && Near(fit2[1],40) && Near(fit2[2],550) && Near(fit2[3],440),"portrait image fits wide selection height with centered horizontal pillarbox");
            Check(Near((fit2[2]-fit2[0])/(fit2[3]-fit2[1]),0.5),"aspect ratio preserved without stretching (portrait)");

            // 3. Smaller square image (100x100) into 400x200 target scales up proportionally to 200x200 centered
            var fit3=FillCapture.FitCenteredBounds(new[]{0.0,0.0,400.0,200.0},100,100);
            Check(Near(fit3[0],100) && Near(fit3[1],0) && Near(fit3[2],300) && Near(fit3[3],200),"smaller image scales up proportionally and stays centered");

            // 4. Reject invalid target bounds and image dimensions
            Reject(()=>FillCapture.FitCenteredBounds(new[]{100.0,200.0,100.0,500.0},200,200),"zero-width target rejected");
            Reject(()=>FillCapture.FitCenteredBounds(new[]{100.0,200.0,500.0,100.0},200,200),"inverted height target rejected");
            Reject(()=>FillCapture.FitCenteredBounds(new[]{0.0,0.0,400.0,400.0},0,200),"zero image width rejected");
            Reject(()=>FillCapture.FitCenteredBounds(new[]{double.NaN,0.0,400.0,400.0},200,200),"NaN bounds rejected");

            // 5. BuildInsertMeta validates snapshot integrity (explicit empty sourceParents is valid; missing/null is rejected)
            var tRoot=SampleTarget();tRoot["sourceParents"]="";
            var metaRoot=FillCapture.BuildInsertMeta(tRoot,1600,800);
            var pb=(double[])metaRoot["placementBounds"];
            Check(Near(pb[0],100) && Near(pb[1],500) && Near(pb[2],900) && Near(pb[3],900) && Json.Str(metaRoot,"sourceParents")=="","explicit empty sourceParents accepted and placementBounds computed");

            var missingParents=SampleTarget();missingParents.Remove("sourceParents");
            Reject(()=>FillCapture.BuildInsertMeta(missingParents,400,400),"missing sourceParents rejected");

            var missingHistory=SampleTarget();missingHistory.Remove("captureHistoryId");
            Reject(()=>FillCapture.BuildInsertMeta(missingHistory,400,400),"missing captureHistoryId rejected");

            var badBounds=SampleTarget();badBounds["bounds"]=new[]{10.0,10.0,10.0,20.0};
            Reject(()=>FillCapture.BuildInsertMeta(badBounds,400,400),"degenerate snapshot bounds rejected");

            // 6. Local PNG verification rejects missing/non-PNG files and accepts real PNGs
            string validPng=Path.Combine(dir,"valid.png");
            using(var bmp=new Bitmap(320,160)){bmp.Save(validPng,ImageFormat.Png);}
            int w,h;
            string verified=FillCapture.VerifyLocalPng(validPng,out w,out h);
            Check(verified==Path.GetFullPath(validPng) && w==320 && h==160,"valid local PNG verified with exact dimensions");

            string root=Path.Combine(dir,"exchange-"+Guid.NewGuid().ToString("N"));
            string localAppData=Path.Combine(dir,"local");
            Check(LinkInbox.RootForProfile(localAppData,root,false)==Path.Combine(localAppData,"DesignFlow"),"normal host uses the Windows application data directory");
            Check(LinkInbox.RootForProfile(localAppData,root,true)==Path.Combine(root,"ps-link-local-app-data","DesignFlow"),"diagnostic host shares only the isolated sender directory");
            string ready,received;
            using(var inbox=new LinkInbox(root)){
                ready=inbox.Ready;received=inbox.ImagePath;
                Check(Json.Str(Json.Object(File.ReadAllText(ready)),"ticket")==inbox.Ticket,"ticket published");
                Reject(()=>{using(var other=new LinkInbox(root)){}},"second receiver rejected");
                Check(!inbox.Matches(inbox.Ticket),"no confirmation before receipt");
                File.Copy(validPng,received);inbox.Seal();
                Check(!File.Exists(ready) && inbox.Matches(inbox.Ticket) && !inbox.Matches("wrong"),"one sealed ticket");
                Reject(()=>inbox.Seal(),"no second delivery");
                Reject(()=>File.WriteAllText(received,"unexpected"),"cannot replace preview before confirmation");
                Check(inbox.Preview().StartsWith("data:image/"),"sealed image preview");
                typeof(LinkInbox).GetField("Expires",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).SetValue(inbox,DateTime.UtcNow.AddSeconds(-1));
                Check(!inbox.Matches(inbox.Ticket),"expired ticket refused");
                Reject(()=>inbox.Preview(),"expired preview refused");
            }
            Check(!File.Exists(ready) && !File.Exists(received),"release removes own files");
            using(var next=new LinkInbox(root)){Check(File.Exists(ready),"released lock reusable");}
            Check(!File.Exists(ready),"cancel revokes ready");
            Reject(()=>{using(var bad=new LinkInbox(root,"any")){}},"unknown assistant cannot be routed");
            foreach(string source in new[]{"desktop","codex","antigravity"})using(var box=new LinkInbox(root,source)){
                var manifest=Json.Object(File.ReadAllText(ready));
                Check(Json.Str(manifest,"route")==source && manifest.Count==4 && box.ImagePath!=received,"fresh single route without PS data: "+source);
            }
            // Repro regression: Windows FileShare.Read lock on ready.json must not swallow delete failure or falsely mark unpublished/cancelled.
            string lockedRoot=Path.Combine(dir,"locked-"+Guid.NewGuid().ToString("N"));
            LinkInbox lockedBox=new LinkInbox(lockedRoot,"codex");
            string lockedReady=lockedBox.Ready, lockedImage=lockedBox.ImagePath;
            using(var reader=new FileStream(lockedReady,FileMode.Open,FileAccess.Read,FileShare.Read)){
                Check(!lockedBox.TryCancel(),"TryCancel reports false while ready.json is held with FileShare.Read");
                Check(!lockedBox.Live && lockedBox.Cancelled && lockedBox.UnpublishPending && File.Exists(lockedReady),"locked cancel stops acceptance without falsely clearing UnpublishPending");
                Reject(()=>lockedBox.Seal(),"cancelled inbox rejects Seal even while ready.json is still locked");
                File.Copy(validPng,lockedImage,true);
                lockedBox.Dispose();
                Check(lockedBox.UnpublishPending && File.Exists(lockedReady),"Dispose preserves UnpublishPending when ready.json delete hits sharing violation");
            }
            Check(lockedBox.TryUnpublish() && !lockedBox.UnpublishPending && !File.Exists(lockedReady),"subsequent TryUnpublish deletes ready.json cleanly once reader closes handle");
            Check(!File.Exists(lockedImage),"cancelled inbox cleans up late PNG");
            // commit.lock busy: non-blocking yield during publish and cancel, automatic cleanup once released, commit.lock never deleted.
            string commitRoot=Path.Combine(dir,"commit-"+Guid.NewGuid().ToString("N"));
            using(var cbox=new LinkInbox(commitRoot,"codex")){
                string cReady=cbox.Ready, cLock=cbox.CommitLock;
                Check(File.Exists(cLock),"commit.lock exists in LinkExchange-v1");
                using(var held=new FileStream(cLock,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                    Check(!cbox.TryCancel() && cbox.UnpublishPending && File.Exists(cReady),"TryCancel yields immediately without blocking while commit.lock is busy");
                }
                Check(cbox.TryCancel() && !cbox.UnpublishPending && !File.Exists(cReady) && File.Exists(cLock),"once commit.lock is released, ready.json is cleaned up while commit.lock is preserved");
            }
            string commitBusyRoot=Path.Combine(dir,"commit-busy-"+Guid.NewGuid().ToString("N"));
            string busyDir=Path.Combine(commitBusyRoot,"LinkExchange-v1");Directory.CreateDirectory(busyDir);
            using(var held=new FileStream(Path.Combine(busyDir,"commit.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                Reject(()=>{using(var blocked=new LinkInbox(commitBusyRoot)){}},"constructor fails fast when commit.lock is held without leaking receiver.lock");
            }
            using(var reusable=new LinkInbox(commitBusyRoot)){Check(File.Exists(reusable.Ready),"receiver.lock was released cleanly after commit.lock contention");}
            // Corrupt ready.json must not throw out of TryUnpublish/Dispose, must not delete unknown manifest, and must stop retrying.
            string corruptRoot=Path.Combine(dir,"corrupt-"+Guid.NewGuid().ToString("N"));
            string corruptReady;
            using(var badBox=new LinkInbox(corruptRoot,"codex")){
                corruptReady=badBox.Ready;
                File.WriteAllText(corruptReady,"{corrupt json");
                Check(!badBox.TryUnpublish() && !badBox.UnpublishPending && File.Exists(corruptReady),"corrupt ready.json does not crash, does not delete unknown manifest, and stops retrying");
            }
            Check(File.Exists(corruptReady),"Dispose does not delete unknown/corrupt ready.json or leak resources");
            // SingleLive process guard: ignore confirmed-exited zombie PID, fail closed on unreadable status or multiple live instances.
            Check(LinkPhotoshopConnection.SingleLive(new[]{"exited-26700","live-27432"},s=>s.StartsWith("exited-"))=="live-27432","confirmed-exited zombie Photoshop PID is excluded when one live instance exists");
            Reject(()=>LinkPhotoshopConnection.SingleLive(new[]{"live-27432","unknown-99999"},s=>{if(s.StartsWith("unknown-"))throw new InvalidOperationException("access denied");return false;}),"unreadable HasExited fails closed instead of skipping");
            Reject(()=>LinkPhotoshopConnection.SingleLive(new[]{"live-1","live-2"},s=>false),"two truly running Photoshop instances are still rejected");
            Reject(()=>LinkPhotoshopConnection.SingleLive(new[]{"exited-1","exited-2"},s=>true),"all-exited process list fails closed");
            string oversized=Path.Combine(dir,"oversized.png");var bytes=File.ReadAllBytes(validPng);
            bytes[18]=128;bytes[19]=0;File.WriteAllBytes(oversized,bytes);
            Reject(()=>FillCapture.VerifyLocalPng(oversized,out w,out h),"oversized PNG header rejected");
            string fakePng=Path.Combine(dir,"fake.png");
            File.WriteAllText(fakePng,"not-a-png-file");
            Reject(()=>FillCapture.VerifyLocalPng(fakePng,out w,out h),"non-PNG file rejected");
            Reject(()=>FillCapture.VerifyLocalPng(Path.Combine(dir,"absent.png"),out w,out h),"missing PNG rejected");
        }finally{
            if(args.Length==0 && Directory.Exists(dir))try{Directory.Delete(dir,true);}catch{}
        }
    }
}
