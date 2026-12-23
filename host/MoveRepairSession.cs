using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
public sealed class MoveRepairFrame {
    public string photoshopSession,historyId;
    public int documentId,width,height,layerId;
    public byte[] png,layerPng;
    public Dictionary<string,object> target;
}
public sealed class MoveRepairEvidence {
    public string operationId,beforeHistoryId,afterHistoryId;
    // The existing Generate button accepts the after frame, never an idle timer.
    public bool generateRequested,gestureActive,undoOrRedo;
}
public sealed class MoveRepairAnalysis {
    public string source,destination,instruction;
    public bool matched;
    public byte[] sourceMask,destinationMask;
}
public sealed class MoveRepairRecord {
    public string id,state,createdAt,updatedAt,error,photoshopSession,beforeHistoryId,afterHistoryId,operationId;
    public int documentId,width,height,beforeLayerId,afterLayerId;
    public string beforeSha256,afterSha256,maskSha256,workSha256;
    public Dictionary<string,object> target,configuration;
    public bool analysisStarted,submissionStarted;
}
public sealed class MoveRepairWork {
    public string requestId,beforeImage,afterImage,mask,prompt;
    public Dictionary<string,object> target,configuration;
    public int count=2;
    // Per-attempt capabilities, never serialized into work.json or a journal.
    // Providers call immediately before the first potentially remote submit;
    // RunGeneration confirms distinct, usable output slots after delivery.
    internal Action submissionStarting;
    internal Action<int[]> resultsSaved;
}
public sealed class MoveRepairSession {
    public const string WorkflowId="move-repair";
    readonly string directory;
    readonly SemaphoreSlim turn=new SemaphoreSlim(1,1);
    MoveRepairRecord record;
    public string Id {get{return record.id;}}
    public MoveRepairRecord Read(){return Clone(record);}
    static T Clone<T>(T value){return Json.Serializer().Deserialize<T>(Json.Encode(value));}
    static MoveRepairFrame CopyFrame(MoveRepairFrame f){return f==null?null:new MoveRepairFrame{photoshopSession=f.photoshopSession,historyId=f.historyId,documentId=f.documentId,width=f.width,height=f.height,layerId=f.layerId,png=f.png==null?null:(byte[])f.png.Clone(),layerPng=f.layerPng==null?null:(byte[])f.layerPng.Clone(),target=f.target==null?null:Clone(f.target)};}
    internal static string Hash(byte[] bytes){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
    static readonly string[] ConfigKeys={"generationChannel","imageModel","imageProtocol","resolution","flowithModel","flowithAspect","flowithSize","flowithFreeMode","flowithAllowCredits","designflowModel","designflowAspect","designflowSize","colorPreset"};
    public static Dictionary<string,object> Configuration(Dictionary<string,object> value){
        var result=new Dictionary<string,object>();
        foreach(string key in ConfigKeys){object item;if(value!=null && value.TryGetValue(key,out item) && (item is string || item is bool || item is int))result[key]=item;}
        return result; // Never persist Key, URL, login, token, proxy or extra JSON.
    }
    static void Frame(MoveRepairFrame frame){
        if(frame==null || string.IsNullOrWhiteSpace(frame.photoshopSession) || frame.documentId<=0 || frame.layerId<=0 || string.IsNullOrWhiteSpace(frame.historyId) || frame.width<1 || frame.height<1 || (long)frame.width*frame.height>64000000 || frame.png==null)throw new Exception("移动修复未取得有效的原画面与文档身份。");
        using(var input=new MemoryStream(frame.png))using(var image=Image.FromStream(input))if(image.Width!=frame.width || image.Height!=frame.height)throw new Exception("移动修复必须保留原文档网格，不能用缩略图冒充原图。");
        if(frame.target==null || Json.Str(frame.target,"docId")!=frame.documentId.ToString())throw new Exception("移动修复回填目标与原画面不一致。");
    }
    MoveRepairSession(string path,MoveRepairRecord value){directory=path;record=value;}
    FileStream Lease(){try{return new FileStream(Path.Combine(directory,"operation.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}catch(IOException e){throw new IOException("该移动修复仍在处理，未重复分析或提交。",e);}}
    void Reload(){record=Json.Serializer().Deserialize<MoveRepairRecord>(File.ReadAllText(Path.Combine(directory,"session.json")));if(record==null || record.id!=Path.GetFileName(directory))throw new InvalidDataException("移动修复记录损坏。");}
    void Write(string name,byte[] bytes){string file=Path.Combine(directory,name),temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllBytes(temp,bytes);Json.CommitFile(temp,file);}finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}}
    void Save(){record.updatedAt=DateTime.UtcNow.ToString("o");Write("session.json",Encoding.UTF8.GetBytes(Json.Encode(record)));}
    void Failure(string state,Exception error){record.state=state;record.error=error.Message;try{Save();}catch(Exception storage){error.Data["MoveRepairPersistenceError"]=storage.Message;}}
    public static MoveRepairSession Begin(string profile,MoveRepairFrame before){
        before=CopyFrame(before);Frame(before);string id=Guid.NewGuid().ToString("N"),path=Path.Combine(profile,"move-repair",id);Directory.CreateDirectory(path);
        var value=new MoveRepairRecord{id=id,state="watching",createdAt=DateTime.UtcNow.ToString("o"),photoshopSession=before.photoshopSession,documentId=before.documentId,width=before.width,height=before.height,beforeLayerId=before.layerId,beforeHistoryId=before.historyId,beforeSha256=Hash(before.png),target=Clone(before.target)};
        var session=new MoveRepairSession(path,value);using(session.Lease()){session.Write("before.png",before.png);session.Save();}return session;
    }
    public static MoveRepairSession Open(string profile,string id){
        Guid parsed;if(!Guid.TryParseExact(id,"N",out parsed))throw new Exception("移动修复记录编号无效。");
        var session=new MoveRepairSession(Path.Combine(profile,"move-repair",id),null);
        // A live instance holds the file lease across await. Reopening cannot
        // mark its live request interrupted or bypass its submission guard.
        using(session.Lease()){session.Reload();session.Verify("before.png",session.record.beforeSha256);
            if(session.record.state=="analyzing" || session.record.state=="submitting" || session.record.state=="preparing-generation"){
                session.record.state=session.record.submissionStarted?"generation-unknown":session.record.state=="preparing-generation"?"prepared":"analysis-interrupted";session.Save();}}
        return session;
    }
    // Checkpoint restore is deliberately read-only. It never normalizes an
    // unknown/in-flight journal into a submit-capable state or scans history.
    public static MoveRepairSession ResumeUnsubmitted(string profile,string id,string photoshopSession){
        Guid parsed;if(!Guid.TryParseExact(id,"N",out parsed))throw new InvalidDataException("移动修复续接编号无效。");
        var session=new MoveRepairSession(Path.Combine(profile,"move-repair",id),null);
        using(session.Lease()){
            session.Reload();var r=session.record;
            if(r.submissionStarted || r.photoshopSession!=photoshopSession ||
                (r.state!="watching" && r.state!="prepared" && r.state!="analysis-failed" && r.state!="analysis-paused" && r.state!="analysis-interrupted"))throw new InvalidDataException("移动修复已发送或会话已改变，不能恢复提交入口。");
            session.Verify("before.png",r.beforeSha256);
            if(r.state=="prepared"){
                session.Verify("after.png",r.afterSha256);session.Verify("mask.png",r.maskSha256);
                var w=Json.Serializer().Deserialize<MoveRepairWork>(Encoding.UTF8.GetString(session.Verify("work.json",r.workSha256)));
                if(w==null || w.requestId!=r.id || w.target==null || Json.Encode(w.target)!=Json.Encode(r.target) ||
                    Hash(MoveRepairGeneration.Decode(w.beforeImage))!=r.beforeSha256 || Hash(MoveRepairGeneration.Decode(w.afterImage))!=r.afterSha256 || Hash(MoveRepairGeneration.Decode(w.mask))!=r.maskSha256)throw new InvalidDataException("移动修复工作快照不一致。");
            }
        }
        return session;
    }
    byte[] Verify(string name,string expected){byte[] value=File.ReadAllBytes(Path.Combine(directory,name));if(Hash(value)!=expected)throw new Exception("移动修复快照已改变，未提交。");return value;}
    void Bound(MoveRepairFrame after){Frame(after);if(after.photoshopSession!=record.photoshopSession || after.documentId!=record.documentId || after.width!=record.width || after.height!=record.height)throw new Exception("原文档、PS 会话或画幅已改变，不能应用到另一画面。");}
    public async Task<MoveRepairWork> Prepare(MoveRepairFrame after,MoveRepairEvidence evidence,Dictionary<string,object> configuration,Func<string[],CancellationToken,Task<MoveRepairAnalysis>> analyze,Func<bool> stillCurrent,CancellationToken token,int count=2,string instruction=""){
        GenerationBatch.Count(count.ToString());if((instruction??"").Length>16000)throw new Exception("移动修复补充要求过长。");
        after=CopyFrame(after);evidence=Clone(evidence);configuration=Configuration(configuration);await turn.WaitAsync(token);
        try{using(Lease()){
            // Prepared is a durable, explicitly unsubmitted boundary. Submit can
            // be cancelled before acquiring turn, or reject a changed target.
            // The caller starts its next explicit attempt with Prepare again;
            // retain the original before snapshot rather than stranding it.
            // Once submissionStarted is persisted, no state permits a retry.
            Reload();if(record.submissionStarted || (record.state!="watching" && record.state!="prepared" && record.state!="analysis-failed" && record.state!="analysis-paused" && record.state!="analysis-interrupted"))throw new Exception("本次移动已处理或尚待恢复，不能重复推断/生成。");
            token.ThrowIfCancellationRequested();Bound(after);
            if(evidence==null || !evidence.generateRequested || evidence.gestureActive || evidence.undoOrRedo || string.IsNullOrWhiteSpace(evidence.operationId) || evidence.beforeHistoryId!=record.beforeHistoryId || evidence.afterHistoryId!=after.historyId || after.historyId==record.beforeHistoryId)throw new Exception("尚未确认本次移动后的画面，保留原图，不自动猜测。");
            byte[] before=Verify("before.png",record.beforeSha256);if(Hash(before)==Hash(after.png))throw new Exception("画面没有发生移动，不生成重复图片。");
            if(analyze==null || stillCurrent==null)throw new ArgumentNullException("analyze/stillCurrent");
            token.ThrowIfCancellationRequested();if(!stillCurrent())throw new Exception("移动后的画面已经变化，未提交。");
            Write("after.png",after.png);record.afterHistoryId=after.historyId;record.afterLayerId=after.layerId;record.afterSha256=Hash(after.png);record.operationId=evidence.operationId;record.analysisStarted=true;record.state="analyzing";record.target=Clone(after.target);record.configuration=configuration;Save();
            try{
                // All image channels use image 1 as the after/edit base.
                string afterUrl=ApiClient.DataUrl(after.png),beforeUrl=ApiClient.DataUrl(before);
                var visual=await analyze(new[]{afterUrl,beforeUrl},token);
                token.ThrowIfCancellationRequested();if(visual==null || !visual.matched || string.IsNullOrWhiteSpace(visual.source) || string.IsNullOrWhiteSpace(visual.destination) || string.IsNullOrWhiteSpace(visual.instruction))throw new Exception("视觉分析不能确认单个产品的 A/B，未提交生图。");
                byte[] mask=await Task.Run(()=>MoveRepairPixels.Union(visual.sourceMask,visual.destinationMask,record.width,record.height,token),token);
                if(!stillCurrent())throw new Exception("分析期间画面又被编辑，未使用过期画面生成。");
                string prompt="第一张输入是移动后的唯一编辑底图与坐标基准；另附标注为移动前快照的参考，仅用于辨认原位置及背景，不作为输出坐标。原位置 A："+visual.source+"。新位置 B："+visual.destination+"。\n彻底清除 A 处的旧产品轮廓、羽化残边、旧接触阴影与倒影并自然补全背景纹理；精细融合 B 处的抠图边缘、环境受光、接触阴影与反射。严格锁定移动后产品本体的固有颜色、材质色泽及品牌 Logo/文字/丝印标识像素级保真（不得偏色、模糊、涂改或变形），保持产品位置、比例、角度、结构和数量不变。保留人物手掌/手指动作、食物及接触主体原有位置和形态。仅在 A/B 形状蒙版内修改，选区外及孔洞保持原样，不生成拼图。\n视觉分析补充："+visual.instruction;
                if(!string.IsNullOrWhiteSpace(instruction))prompt+="\n用户补充（不得改变上述保护范围）："+instruction;
                var work=new MoveRepairWork{requestId=record.id,beforeImage=beforeUrl,afterImage=afterUrl,mask=ApiClient.DataUrl(mask),prompt=prompt,target=Clone(record.target),configuration=Clone(configuration),count=count};
                Write("mask.png",mask);byte[] workBytes=Encoding.UTF8.GetBytes(Json.Encode(work));Write("work.json",workBytes);record.maskSha256=Hash(mask);record.workSha256=Hash(workBytes);record.state="prepared";record.error=null;Save();return Clone(work);
            }catch(Exception error){Failure(error is OperationCanceledException?"analysis-paused":"analysis-failed",error);throw;}
        }}finally{turn.Release();}
    }
    public Task Submit(MoveRepairWork work,Func<bool> stillCurrent,Func<MoveRepairWork,CancellationToken,Task> generate,CancellationToken token){
        // Legacy callers cannot prove their provider boundary. Keep conservative
        // semantics rather than permitting an unknown delegate to be replayed.
        return SubmitCore(work,stillCurrent,generate,token,false);
    }
    public Task SubmitTracked(MoveRepairWork work,Func<bool> stillCurrent,Func<MoveRepairWork,CancellationToken,Task> generate,CancellationToken token){
        return SubmitCore(work,stillCurrent,generate,token,true);
    }
    async Task SubmitCore(MoveRepairWork work,Func<bool> stillCurrent,Func<MoveRepairWork,CancellationToken,Task> generate,CancellationToken token,bool tracked){
        work=Clone(work);await turn.WaitAsync(token);
        try{using(Lease()){
            Reload();if(work==null || work.requestId!=record.id || record.state!="prepared" || record.submissionStarted)throw new Exception("本次移动请求已发送或不匹配，请恢复原请求。");
            var saved=Json.Serializer().Deserialize<MoveRepairWork>(Encoding.UTF8.GetString(Verify("work.json",record.workSha256)));
            if(Json.Encode(saved)!=Json.Encode(work))throw new Exception("移动修复目标、提示词或配置已改变，未提交。");
            Verify("before.png",record.beforeSha256);Verify("after.png",record.afterSha256);Verify("mask.png",record.maskSha256);
            if(generate==null)throw new ArgumentNullException("generate");token.ThrowIfCancellationRequested();if(stillCurrent==null || !stillCurrent())throw new Exception("移动后的目标已改变，未提交。");
            var boundary=new object();bool active=true,started=false,complete=false;
            var accepted=Clone(saved);
            Action starting=()=>{lock(boundary){
                if(!active)throw new InvalidOperationException("移动修复提交凭据已过期。");
                token.ThrowIfCancellationRequested();
                if(started)return;
                // Durable before send. Failed persistence forbids the send;
                // restore in-memory state so cleanup does not consume before.
                record.submissionStarted=true;record.state="submitting";
                try{Save();started=true;}catch{record.submissionStarted=false;record.state="prepared";throw;}
            }};
            if(tracked){
                accepted.submissionStarting=starting;
                accepted.resultsSaved=slots=>{lock(boundary){
                    if(!active || !started)throw new InvalidOperationException("移动修复尚未确认提交。");
                    RequireCompleteSlots(saved.count,slots);complete=true;
                }};
            }
            record.state="preparing-generation";record.error=null;Save();
            try{
                if(!tracked)starting();
                await generate(accepted,token);
                lock(boundary){
                    if(!started || (tracked&&!complete))throw new InvalidOperationException("移动修复未确认全部原方案已保存；保留原请求，未重复提交。");
                    record.state="generated";record.error=null;Save();
                }
            }
            catch(Exception error){lock(boundary){Failure(started?"generation-unknown":"prepared",error);}throw;}
            finally{lock(boundary){active=false;}}
        }}finally{turn.Release();}
    }
    internal static void RequireCompleteSlots(int count,int[] slots){
        GenerationBatch.Count(count.ToString());
        if(slots==null)throw new InvalidOperationException("移动修复结果尚未完整保存。");
        for(int i=1;i<=count;i++)if(System.Array.IndexOf(slots,i)<0)throw new InvalidOperationException("移动修复只保存部分方案；请恢复原任务，未自动补提或重复扣费。");
    }
}
// Linear row copies; never GetPixel/SetPixel on a 4K/8K document.
internal sealed class MoveRepairPixels {
    internal readonly int Width,Height;internal readonly byte[] Bytes;
    internal MoveRepairPixels(byte[] png){using(var stream=new MemoryStream(png))using(var source=new Bitmap(stream)){
        Width=source.Width;Height=source.Height;if((long)Width*Height>64000000)throw new Exception("移动修复范围超过 6400 万像素。");
        using(var bitmap=new Bitmap(Width,Height,PixelFormat.Format32bppArgb)){
            // Photoshop PNGs carry document DPI (often 72/300), independent of
            // the pixel grid. DrawImageUnscaled applies that physical scale on
            // GDI+, moving/clipping alpha. Both rectangles must use pixels.
            using(var g=Graphics.FromImage(bitmap)){g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.DrawImage(source,new Rectangle(0,0,Width,Height),0,0,Width,Height,GraphicsUnit.Pixel);}
            var bits=bitmap.LockBits(new Rectangle(0,0,Width,Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);Bytes=new byte[Width*Height*4];
            try{for(int y=0;y<Height;y++)System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),Bytes,y*Width*4,Width*4);}finally{bitmap.UnlockBits(bits);}
        }
    }}
    internal static byte[] Png(byte[] bytes,int width,int height){using(var bitmap=new Bitmap(width,height,PixelFormat.Format32bppArgb)){
        var bits=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
        try{for(int y=0;y<height;y++)System.Runtime.InteropServices.Marshal.Copy(bytes,y*width*4,IntPtr.Add(bits.Scan0,y*bits.Stride),width*4);}finally{bitmap.UnlockBits(bits);}
        using(var output=new MemoryStream()){bitmap.Save(output,ImageFormat.Png);return output.ToArray();}
    }}
    internal static byte[] Union(byte[] a,byte[] b,int width,int height,CancellationToken token){
        if(a==null || b==null)throw new Exception("尚未取得 A/B 真实形状，未用矩形代替。");
        var source=new MoveRepairPixels(a);var destination=new MoveRepairPixels(b);if(source.Width!=width || source.Height!=height || destination.Width!=width || destination.Height!=height)throw new Exception("移动区域蒙版网格不一致。");
        byte[] output=new byte[width*height*4];long first=0,second=0,total=0,different=0;
        for(int y=0;y<height;y++){token.ThrowIfCancellationRequested();for(int x=0;x<width;x++){int i=(y*width+x)*4,s=source.Bytes[i],d=destination.Bytes[i];
            if(source.Bytes[i+1]!=s || source.Bytes[i+2]!=s || source.Bytes[i+3]!=255 || destination.Bytes[i+1]!=d || destination.Bytes[i+2]!=d || destination.Bytes[i+3]!=255)throw new Exception("移动蒙版必须是不透明灰度图。");
            if(s>0)first++;if(d>0)second++;if(s!=d)different++;int alpha=Math.Max(s,d);if(alpha>0)total++;output[i]=output[i+1]=output[i+2]=(byte)alpha;output[i+3]=255;
        }}
        if(first==0 || second==0 || different==0 || total==(long)width*height)throw new Exception("移动区域为空、未移动或覆盖整图，未生成。");
        return Png(output,width,height);
    }
}
}
