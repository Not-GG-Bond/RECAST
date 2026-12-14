using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class MoveRepairTests {
    static int checks;static string folder;const int W=256,H=192;
    static byte[] before,after,layer,sourceMask,destMask;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);checks++;}
    static async Task Reject(Func<Task> work,string name){bool rejected=false;try{await work();}catch{rejected=true;}Check(rejected,name);}
    static byte[] Background(){var b=new byte[W*H*4];for(int y=0;y<H;y++)for(int x=0;x<W;x++){int i=(y*W+x)*4;b[i]=(byte)(90+x/3);b[i+1]=(byte)(120+y/3);b[i+2]=190;b[i+3]=255;}return b;}
    static bool Shape(int x,int y){return x>=0&&y>=0&&x<42&&y<44 && x+y>11 && !(x>=12&&x<30&&y>=12&&y<31);}
    static void Object(byte[] bytes,int left,int top,bool mask){for(int y=0;y<44;y++)for(int x=0;x<42;x++)if(Shape(x,y)){int i=((top+y)*W+left+x)*4;bytes[i]=mask?(byte)255:(byte)(20+(x*41+y*13)%210);bytes[i+1]=mask?(byte)255:(byte)(30+(x*17+y*23)%200);bytes[i+2]=mask?(byte)255:(byte)(15+(x*29+y*47)%220);bytes[i+3]=255;}}
    static void Assets(){var b=Background();Object(b,30,35,false);before=MoveRepairPixels.Png(b,W,H);var a=Background();Object(a,150,95,false);after=MoveRepairPixels.Png(a,W,H);var l=new byte[W*H*4];Object(l,150,95,false);layer=MoveRepairPixels.Png(l,W,H);}
    static byte[] ConstantChannel(byte[] png,int channel){var pixels=new MoveRepairPixels(png);for(int i=channel;i<pixels.Bytes.Length;i+=4)pixels.Bytes[i]=70;return MoveRepairPixels.Png(pixels.Bytes,W,H);}
    static byte[] DpiPng(byte[] bytes,float dpi){using(var bitmap=new System.Drawing.Bitmap(W,H,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
        bitmap.SetResolution(dpi,dpi);var bits=bitmap.LockBits(new System.Drawing.Rectangle(0,0,W,H),System.Drawing.Imaging.ImageLockMode.WriteOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try{for(int y=0;y<H;y++)System.Runtime.InteropServices.Marshal.Copy(bytes,y*W*4,IntPtr.Add(bits.Scan0,y*bits.Stride),W*4);}finally{bitmap.UnlockBits(bits);}
        using(var stream=new MemoryStream()){bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);return stream.ToArray();}
    }}
    static string Visual(bool repeated=false){return Json.Encode(new{matched=true,objectCount=1,ambiguous=false,translationOnly=true,protectedSubjectsIncluded=false,sourceBox=repeated?new[]{.03,.08,.58,.55}:new[]{.05,.08,.4,.55},destinationBox=new[]{.53,.43,.83,.82},source="左上角产品",destination="右下角同一产品",instruction="补全原位条纹，融合产品接触影，不改变食物"});}
    static MoveRepairFrame Frame(bool original){return new MoveRepairFrame{photoshopSession="test-session/1",documentId=17,width=W,height=H,layerId=original?5:9,historyId=original?"100":"105",png=original?before:after,layerPng=original?null:layer,target=new Dictionary<string,object>{{"docId",17},{"docName","test.psd"},{"sourceLayerId",original?5:9},{"docWidth",W},{"docHeight",H},{"pixelWidth",W},{"pixelHeight",H},{"bounds",new[]{0,0,W,H}},{"photoshopSession","test-session/1"}}};}
    static MoveRepairEvidence Evidence(){return new MoveRepairEvidence{operationId=Guid.NewGuid().ToString("N"),beforeHistoryId="100",afterHistoryId="105",generateRequested=true};}
    static Task<MoveRepairAnalysis> Analyze(string[] images,CancellationToken token){Check(images[0]==ApiClient.DataUrl(after)&&images[1]==ApiClient.DataUrl(before),"visual image labels/order reflect after then before");return Task.FromResult(MoveRepairGeometry.Build(before,after,layer,Visual(),token));}
    static void Main(){folder=Path.Combine(Path.GetTempPath(),"aifill-move-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);try{Run().GetAwaiter().GetResult();Console.WriteLine("Checks: "+checks+"; synthetic PNG and journal only; no PS, planner, account or image request.");}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}finally{Directory.Delete(folder,true);}}
    static async Task Run(){
        Assets();var visual=MoveRepairGeometry.Build(before,after,layer,Visual(),CancellationToken.None);sourceMask=visual.sourceMask;destMask=visual.destinationMask;
        var originalLayer=new MoveRepairPixels(layer).Bytes;
        foreach(float dpi in new[]{72f,96f,300f}){
            var encoded=DpiPng(originalLayer,dpi);var decoded=new MoveRepairPixels(encoded);
            Check(decoded.Width==W&&decoded.Height==H&&decoded.Bytes.SequenceEqual(originalLayer),dpi+" DPI keeps decoded pixel positions, RGB and alpha unchanged");
            var matched=MoveRepairGeometry.Build(DpiPng(new MoveRepairPixels(before).Bytes,dpi),DpiPng(new MoveRepairPixels(after).Bytes,dpi),encoded,Visual(),CancellationToken.None);
            Check(new MoveRepairPixels(matched.sourceMask).Bytes.SequenceEqual(new MoveRepairPixels(sourceMask).Bytes)&&new MoveRepairPixels(matched.destinationMask).Bytes.SequenceEqual(new MoveRepairPixels(destMask).Bytes),dpi+" DPI gives identical A/B geometry and hole masks");
        }
        var partial=(byte[])originalLayer.Clone();int translucent=((95+5)*W+150+20)*4;partial[translucent]=61;partial[translucent+1]=127;partial[translucent+2]=193;partial[translucent+3]=128;
        Check(new MoveRepairPixels(DpiPng(partial,72f)).Bytes.SequenceEqual(partial),"72 DPI pixel copy preserves partially transparent RGB/alpha without compositing");
        foreach(float dpi in new[]{72f,96f,300f}){
            string mask=ApiClient.DataUrl(DpiPng(partial,dpi));string[] guide=ApiClient.ReferenceEditImages(new[]{"base","product-reference"},mask);
            Check(guide.Length==3&&guide[0]=="base"&&guide[1]=="product-reference",dpi+" DPI mask guide keeps original reference order");
            byte[] bytes=Convert.FromBase64String(guide[2].Split(',')[1]);using(var stream=new MemoryStream(bytes))using(var image=new System.Drawing.Bitmap(stream)){
                bool exact=image.Width==W&&image.Height==H;
                for(int y=0;y<H;y++)for(int x=0;x<W;x++){var p=image.GetPixel(x,y);int expected=255-partial[(y*W+x)*4+3];exact&=p.R==expected&&p.G==expected&&p.B==expected&&p.A==255;}
                Check(exact,dpi+" DPI external visual guide preserves all shape, protected hole and partial alpha coordinates");
            }
        }
        string fixture=Path.Combine("tests","fixtures","move-repair");
        var capturedLayer=new MoveRepairPixels(File.ReadAllBytes(Path.Combine(fixture,"captured-layer.png")));
        int minX=W,minY=H,maxX=0,maxY=0,opaque=0;
        for(int y=0;y<H;y++)for(int x=0;x<W;x++)if(capturedLayer.Bytes[(y*W+x)*4+3]>8){minX=Math.Min(minX,x);minY=Math.Min(minY,y);maxX=Math.Max(maxX,x+1);maxY=Math.Max(maxY,y+1);opaque++;}
        Check(minX==150&&minY==95&&maxX==192&&maxY==139&&opaque==1428,"saved actual Photoshop 72.009 DPI capture keeps original 150/95/192/139 alpha bounds");
        var captured=MoveRepairGeometry.Build(File.ReadAllBytes(Path.Combine(fixture,"captured-before.png")),File.ReadAllBytes(Path.Combine(fixture,"captured-after.png")),File.ReadAllBytes(Path.Combine(fixture,"captured-layer.png")),Visual(),CancellationToken.None);
        Check(new MoveRepairPixels(captured.destinationMask).Bytes[((95+5)*W+150+20)*4]==255&&new MoveRepairPixels(captured.destinationMask).Bytes[((95+21)*W+150+21)*4]==0,"saved real capture passes A/B geometry with interior hole protected offline");
        var s=new MoveRepairPixels(sourceMask);var d=new MoveRepairPixels(destMask);
        Check(s.Bytes[((35+5)*W+30+20)*4]==255&&d.Bytes[((95+5)*W+150+20)*4]==255,"actual product shape locates both source and destination");
        Check(s.Bytes[((35+21)*W+30+21)*4]==0&&d.Bytes[((95+21)*W+150+21)*4]==0,"interior cutout holes remain protected");
        Check(s.Bytes[(20*W+20)*4]==0&&d.Bytes[(160*W+220)*4]==0,"visual rectangular guides never become fill masks");
        Check(s.Bytes[(35*W+30)*4]==0,"nonrectangular cut corner remains protected");
        var pinBefore=new MoveRepairPixels(before).Bytes;var pinAfter=new MoveRepairPixels(after).Bytes;var pinLayer=new MoveRepairPixels(layer).Bytes;
        for(int y=4;y<6;y++)for(int x=18;x<20;x++){
            int a=((35+y)*W+30+x)*4,b=((95+y)*W+150+x)*4;
            var bg=Background();Array.Copy(bg,a,pinBefore,a,4);Array.Copy(bg,b,pinAfter,b,4);pinLayer[b+3]=0;
        }
        var pin=MoveRepairGeometry.Build(MoveRepairPixels.Png(pinBefore,W,H),MoveRepairPixels.Png(pinAfter,W,H),MoveRepairPixels.Png(pinLayer,W,H),Visual(),CancellationToken.None);
        Check(new MoveRepairPixels(pin.sourceMask).Bytes[((35+4)*W+30+18)*4]==0&&new MoveRepairPixels(pin.destinationMask).Bytes[((95+4)*W+150+18)*4]==0,"two-pixel enclosed holes survive the outer cleanup rim");
        var greenBlue=MoveRepairGeometry.Build(ConstantChannel(before,2),ConstantChannel(after,2),ConstantChannel(layer,2),Visual(),CancellationToken.None);
        Check(new MoveRepairPixels(greenBlue.sourceMask).Bytes[((35+5)*W+30+20)*4]==255,"unique green/blue texture works when red is constant");
        var flatBefore=ConstantChannel(ConstantChannel(ConstantChannel(before,0),1),2);
        var flatAfter=ConstantChannel(ConstantChannel(ConstantChannel(after,0),1),2);
        var flatLayer=ConstantChannel(ConstantChannel(ConstantChannel(layer,0),1),2);
        await Reject(()=>Task.Run(()=>MoveRepairGeometry.Build(flatBefore,flatAfter,flatLayer,Visual(),CancellationToken.None)),"genuinely textureless objects remain rejected");
        var duplicate=Background();Object(duplicate,30,35,false);Object(duplicate,95,35,false);
        await Reject(()=>Task.Run(()=>MoveRepairGeometry.Build(MoveRepairPixels.Png(duplicate,W,H),after,layer,Visual(true),CancellationToken.None)),"repeated identical products in source search reject ambiguous match");
        var distant=Background();Object(distant,30,35,false);Object(distant,205,18,false);
        var copied=new MoveRepairPixels(MoveRepairPixels.Png(distant,W,H)).Bytes;Object(copied,150,95,false);
        await Reject(()=>Task.Run(()=>MoveRepairGeometry.Build(MoveRepairPixels.Png(distant,W,H),MoveRepairPixels.Png(copied,W,H),layer,Visual(),CancellationToken.None)),"duplicate source outside model search box cannot pass a false unique claim");
        var altered=new MoveRepairPixels(after).Bytes;for(int y=155;y<175;y++)for(int x=8;x<35;x++)altered[(y*W+x)*4]=0;
        await Reject(()=>Task.Run(()=>MoveRepairGeometry.Build(before,MoveRepairPixels.Png(altered,W,H),layer,Visual(),CancellationToken.None)),"unrelated edits outside A/B cannot silently join the repair");
        var protectedVisual=Json.Object(Visual());protectedVisual["protectedSubjectsIncluded"]=true;
        await Reject(()=>Task.Run(()=>MoveRepairGeometry.Build(before,after,layer,Json.Encode(protectedVisual),CancellationToken.None)),"hand/food in target layer is rejected instead of including it as product");
        var config=new Dictionary<string,object>{{"generationChannel","flowith"},{"flowithModel","original-model"},{"imageModel","original-model"},{"flowithFreeMode",true},{"apiKey","FAKE-DO-NOT-PERSIST"},{"baseUrl","https://invalid"}};
        var session=MoveRepairSession.Begin(folder,Frame(true));var work=await session.Prepare(Frame(false),Evidence(),config,Analyze,()=>true,CancellationToken.None);
        Check(work.count==2&&work.target["docId"].ToString()=="17"&&work.target["sourceLayerId"].ToString()=="9","new cutout layer accepted and default two results bind original document/new layer");
        Check(!Json.Encode(session.Read()).Contains("FAKE-DO-NOT-PERSIST")&&!Json.Encode(work.configuration).Contains("baseUrl"),"persistent work only contains safe configuration metadata");
        Check(Json.Str(config,"flowithModel")=="original-model"&&Json.Bool(config,"flowithFreeMode"),"preparation never overwrites channel model or free mode");
        int submits=0;await session.Submit(work,()=>true,(w,t)=>{submits++;return Task.FromResult(true);},CancellationToken.None);
        Check(submits==1&&session.Read().state=="generated","accepted work crosses one shared batch submission boundary");
        await Reject(()=>session.Submit(work,()=>true,(w,t)=>{submits++;return Task.FromResult(true);},CancellationToken.None),"completed work cannot submit twice");Check(submits==1,"duplicate request incurs no new generation callback");
        var unknown=MoveRepairSession.Begin(folder,Frame(true));var unknownWork=await unknown.Prepare(Frame(false),Evidence(),config,Analyze,()=>true,CancellationToken.None);
        await Reject(()=>unknown.Submit(unknownWork,()=>true,(w,t)=>{throw new IOException("ack lost");},CancellationToken.None),"lost generation acknowledgement is propagated");
        var reopened=MoveRepairSession.Open(folder,unknown.Id);Check(reopened.Read().state=="generation-unknown"&&reopened.Read().submissionStarted,"unknown acknowledgement survives reopen without claiming unpaid or stopped");
        await Reject(()=>reopened.Submit(unknownWork,()=>true,(w,t)=>{throw new Exception("must not run");},CancellationToken.None),"unknown generation does not automatically resubmit");
        foreach(string mismatch in new[]{"document","session","grid","history"}){
            var f=Frame(false);var e=Evidence();if(mismatch=="document"){f.documentId=18;f.target["docId"]=18;}if(mismatch=="session")f.photoshopSession="other";if(mismatch=="grid")f.width++;if(mismatch=="history")e.beforeHistoryId="other";
            var invalid=MoveRepairSession.Begin(folder,Frame(true));int calls=0;await Reject(()=>invalid.Prepare(f,e,config,(i,t)=>{calls++;return Analyze(i,t);},()=>true,CancellationToken.None),"changed "+mismatch+" stops before visual model");Check(calls==0,"no analysis for mismatched "+mismatch);
        }
        var changed=MoveRepairSession.Begin(folder,Frame(true));int checksCurrent=0;
        await Reject(()=>changed.Prepare(Frame(false),Evidence(),config,Analyze,()=>++checksCurrent==1,CancellationToken.None),"history/target changed during vision prevents prepared generation");
        Check(changed.Read().state=="analysis-failed"&&!changed.Read().submissionStarted,"failed analysis remains non-submitted");
        var cancelled=MoveRepairSession.Begin(folder,Frame(true));using(var stop=new CancellationTokenSource()){
            await Reject(()=>cancelled.Prepare(Frame(false),Evidence(),config,(i,t)=>{stop.Cancel();return Analyze(i,t);},()=>true,stop.Token),"cancelled vision does not generate");
            Check(cancelled.Read().state=="analysis-paused"&&!cancelled.Read().submissionStarted,"cancelled analysis is persisted and not a remote cancellation");
        }
        var retried=await cancelled.Prepare(Frame(false),Evidence(),config,Analyze,()=>true,CancellationToken.None);
        Check(retried.beforeImage==ApiClient.DataUrl(before)&&cancelled.Read().state=="prepared","explicit retry after analysis cancellation reuses original before without another PS baseline");
        var leased=MoveRepairSession.Begin(folder,Frame(true));var gate=new TaskCompletionSource<MoveRepairAnalysis>();int analyzed=0;
        var running=leased.Prepare(Frame(false),Evidence(),config,(i,t)=>{analyzed++;return gate.Task;},()=>true,CancellationToken.None);
        await Reject(()=>Task.Run(()=>MoveRepairSession.Open(folder,leased.Id)),"second session instance cannot bypass an in-flight analysis lease");
        gate.SetResult(visual);var prepared=await running;Check(analyzed==1,"one visual analysis per accepted movement");
        prepared.target["docId"]=19;await Reject(()=>leased.Submit(prepared,()=>true,(w,t)=>{throw new Exception("must not run");},CancellationToken.None),"modified work target is rejected before submission");
        prepared.target["docId"]=17;prepared.prompt+=" altered";await Reject(()=>leased.Submit(prepared,()=>true,(w,t)=>Task.FromResult(true),CancellationToken.None),"modified instruction is rejected before submission");
        var refs=new[]{new ReferenceInput{Name="brand",DataUrl=ApiClient.DataUrl(before),MentionId=7,Role="identity",Note="",Source="upload"}};
        var payload=new Dictionary<string,object>{{"prompt","参考 @参考图7"},{"references",new[]{new Dictionary<string,object>{{"name","brand"},{"dataUrl",refs[0].DataUrl},{"mentionId",7},{"role","identity"},{"note",""},{"source","upload"}}}}};
        var request=MoveRepairGeneration.Request(payload,work,refs);var mapped=ReferenceInput.Read(request);
        Check(mapped.Length==2&&mapped[0].MentionId==7&&mapped[1].MentionId==8&&Json.Str(request,"prompt").Contains("@参考图8"),"before reference is appended with a fresh id without renumbering brand reference");
        Check(Json.Str(request,"count")=="2"&&Json.Bool(request,"countExplicit")&&Json.Str(request,"promptMode")=="direct","shared batch receives explicit two and does not plan a second time");
        Check(Json.Array(payload,"references").Length==1&&Json.Str(payload,"prompt")=="参考 @参考图7","task-local payload does not mutate ordinary draft references");
        var capture=MoveRepairGeneration.Capture(work);var meta=(Dictionary<string,object>)capture["meta"];
        Check(Json.Bool(meta,"selection")&&!Json.Bool(meta,"global")&&!Json.Bool(meta,"autoExpand")&&Json.Str(meta,"moveRepairId")==work.requestId,"generated A/B mask stays local with immutable task identity");
        var capturedMask=new MoveRepairPixels(MoveRepairGeneration.Decode(Json.Str(capture,"mask")));var workMask=new MoveRepairPixels(MoveRepairGeneration.Decode(work.mask));
        Check(Json.Str(capture,"image")==work.afterImage&&Enumerable.Range(0,workMask.Width*workMask.Height).All(i=>capturedMask.Bytes[i*4+3]==255-workMask.Bytes[i*4]),"shared generation uses frozen after image and inverse-alpha mask with exact computed coverage");
        var large=new byte[2048*2048*4];for(int i=3;i<large.Length;i+=4)large[i]=255;var one=(byte[])large.Clone();one[4000]=one[4001]=one[4002]=255;var two=(byte[])large.Clone();two[8000]=two[8001]=two[8002]=255;
        using(var stop=new CancellationTokenSource()){stop.Cancel();await Reject(()=>Task.Run(()=>MoveRepairPixels.Union(MoveRepairPixels.Png(one,2048,2048),MoveRepairPixels.Png(two,2048,2048),2048,2048,stop.Token)),"large mask processing respects cancellation before pixel union finishes");}
    }
}
