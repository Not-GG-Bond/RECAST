using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
// This is a local response receipt, NOT a remote job ID. It can only replay
// composition of bytes already returned by the API; it cannot submit a model.
internal sealed class ApiResponseBatch {
    public int version=1;
    public string batchId,output,created,referenceHash,maskHash;
    public Dictionary<string,object>[] deliveries;
}
internal sealed class ApiResponseReceipt {
    public int index;
    public string sha256;
}
internal sealed class ApiResponseJournal {
    readonly string root;
    internal ApiResponseJournal(string profile){root=Path.Combine(profile,"api-responses");}
    static string Id(string id){Guid g;if(!Guid.TryParseExact(id,"N",out g))throw new ArgumentException("本地结果编号无效，未重新生成。");return id;}
    string Record(string id){return Path.Combine(root,Id(id)+".json");}
    static string Assets(ApiResponseBatch b){return Path.Combine(ResultStorage.Normalize(b.output),".recast-api-responses",Id(b.batchId));}
    static string Hash(byte[] b){using(var s=SHA256.Create())return BitConverter.ToString(s.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
    static byte[] Utf8(string s){return new System.Text.UTF8Encoding(false).GetBytes(s??"");}
    static void Write(string path,byte[] bytes){
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}Json.CommitFile(temp,path);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static void Validate(ApiResponseBatch b){
        if(b==null || b.version!=1 || b.deliveries==null || b.deliveries.Length<1 || b.deliveries.Length>4)throw new IOException("本地结果记录不完整。");
        Id(b.batchId);if(ResultStorage.Normalize(b.output).Length==0)throw new IOException("本地结果目录无效。");
        for(int i=0;i<b.deliveries.Length;i++){
            var d=b.deliveries[i];
            if(d==null || CodexRpc.GetObject(d,"meta")==null || Json.Str(d,"batchId")!=b.batchId || Json.Str(d,"index")!=(i+1).ToString() || Json.Str(d,"count")!=b.deliveries.Length.ToString() || ResultStorage.Normalize(Json.Str(d,"output"))!=b.output)throw new IOException("本地结果方案身份不一致。");
            var m=CodexRpc.GetObject(d,"meta");var first=CodexRpc.GetObject(b.deliveries[0],"meta");
            foreach(string key in new[]{"creationId","creationRequestId","docId","photoshopSession"})if(Json.Str(m,key)!=Json.Str(first,key))throw new IOException("本地结果目标身份不一致。");
        }
    }
    internal ApiResponseBatch Prepare(Dictionary<string,object>[] deliveries){
        if(deliveries==null || deliveries.Length==0)throw new ArgumentException("缺少原方案信息。");
        var first=deliveries[0];string reference=Json.Str(first,"reference"),mask=Json.Str(first,"mask");
        var b=new ApiResponseBatch{batchId=Json.Str(first,"batchId"),output=ResultStorage.Normalize(Json.Str(first,"output")),created=DateTime.UtcNow.ToString("o"),referenceHash=Hash(Utf8(reference)),maskHash=Hash(Utf8(mask))};
        b.deliveries=deliveries.Select(d=>{
            if(Json.Str(d,"reference")!=reference || Json.Str(d,"mask")!=mask)throw new ArgumentException("同批输入快照不一致。");
            var copy=new Dictionary<string,object>(d);copy.Remove("reference");copy.Remove("mask");
            // Never journal a live settings dictionary, endpoint or credential.
            var s=(Dictionary<string,object>)d["settings"];
            copy["settings"]=new Dictionary<string,object>{{"imageModel",Json.Str(s,"imageModel")},{"colorPreset",ColorPreset.Selected(s)},{"generationChannel","api"}};
            return Json.Object(Json.Encode(copy));
        }).ToArray();
        Validate(b);Directory.CreateDirectory(root);string assets=Assets(b);
        if(File.Exists(Record(b.batchId)) || Directory.Exists(assets))throw new IOException("本地结果编号已存在，未覆盖原请求。");
        Directory.CreateDirectory(assets);Write(Path.Combine(assets,"reference.txt"),Utf8(reference));Write(Path.Combine(assets,"mask.txt"),Utf8(mask));
        Write(Record(b.batchId),Utf8(Json.Encode(b)));return b;
    }
    internal ApiResponseBatch Load(string id){var b=Json.Serializer().Deserialize<ApiResponseBatch>(File.ReadAllText(Record(id)));Validate(b);if(b.batchId!=id)throw new IOException("本地结果编号不匹配。");return b;}
    static void Slot(ApiResponseBatch b,int slot){Validate(b);if(slot<1 || slot>b.deliveries.Length)throw new ArgumentOutOfRangeException("slot");}
    static string ReceiptPath(ApiResponseBatch b,int slot){return Path.Combine(Assets(b),"slot-"+slot+".json");}
    static string ImagePath(ApiResponseBatch b,int slot){return Path.Combine(Assets(b),"slot-"+slot+".image");}
    // A signed image URL can grant access to the result. Keep it encrypted in the
    // user profile only, scoped to this slot. It never goes to the UI or logs.
    string Ticket(ApiResponseBatch b,int slot){Slot(b,slot);return Path.Combine(root,b.batchId+"-"+slot+".download");}
    internal void RememberDownload(ApiResponseBatch b,int slot,string address){
        ApiClient.ValidateUrl(address);
        try{Write(Ticket(b,slot),ProtectedData.Protect(Utf8(address),Utf8(b.batchId+":"+slot),DataProtectionScope.CurrentUser));}
        catch(IOException){}catch(UnauthorizedAccessException){}catch(CryptographicException){}
    }
    internal int[] Downloads(ApiResponseBatch b){
        Validate(b);return Enumerable.Range(1,b.deliveries.Length).Where(i=>File.Exists(Ticket(b,i)) && !Valid(b,i)).ToArray();
    }
    internal async Task ResumeDownload(ApiResponseBatch b,int slot,ApiClient api,CancellationToken token){
        string ticket=Ticket(b,slot);
        string address=System.Text.Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(ticket),Utf8(b.batchId+":"+slot),DataProtectionScope.CurrentUser));
        string image=await api.DownloadImage(address,token).ConfigureAwait(false);
        Receive(b,slot,new[]{image});
    }
    internal void Receive(ApiResponseBatch b,int slot,string[] images){
        Slot(b,slot);if(images==null || images.Length==0 || !images[0].StartsWith("data:image/",StringComparison.Ordinal) || images[0].IndexOf(";base64,",StringComparison.Ordinal)<0)throw new IOException("API 未返回可保存的图片。");
        byte[] bytes=Convert.FromBase64String(images[0].Substring(images[0].IndexOf(',')+1));if(bytes.Length==0 || bytes.Length>80*1024*1024)throw new IOException("API 原图大小无效。");
        string hash=Hash(bytes);
        if(File.Exists(ReceiptPath(b,slot)) && Receipt(b,slot).sha256!=hash)throw new IOException("原方案已有不同结果，未覆盖。");
        if(!File.Exists(ReceiptPath(b,slot)) && File.Exists(ImagePath(b,slot)) && !Matches(ImagePath(b,slot),hash))throw new IOException("原图与新结果不同，未覆盖。");
        if(!Matches(ImagePath(b,slot),hash))Write(ImagePath(b,slot),bytes);
        if(!File.Exists(ReceiptPath(b,slot)))Write(ReceiptPath(b,slot),Utf8(Json.Encode(new ApiResponseReceipt{index=slot,sha256=hash})));
        try{File.Delete(Ticket(b,slot));}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal async Task<string[]> Request(ApiResponseBatch b,int slot,Func<Task<string[]>> generate){
        var images=await generate().ConfigureAwait(false);
        // Even when Stop races a completed response, finish its local receipt.
        // No cancellation token here: no new network or PS work is started.
        await Task.Run(()=>Receive(b,slot,images)).ConfigureAwait(false);return images;
    }
    ApiResponseReceipt Receipt(ApiResponseBatch b,int slot){Slot(b,slot);var r=Json.Serializer().Deserialize<ApiResponseReceipt>(File.ReadAllText(ReceiptPath(b,slot)));if(r==null || r.index!=slot)throw new IOException("本地结果槽位无效。");return r;}
    static bool Matches(string path,string hash){
        if(!File.Exists(path))return false;
        using(var file=File.OpenRead(path))using(var sha=SHA256.Create()){
            return file.Length>0 && file.Length<=80L*1024*1024 && BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant()==hash;
        }
    }
    bool Valid(ApiResponseBatch b,int slot){
        try{return File.Exists(ReceiptPath(b,slot)) && Matches(ImagePath(b,slot),Receipt(b,slot).sha256);}
        catch(Exception e){if(e is OutOfMemoryException)throw;return false;}
    }
    bool Exists(ApiResponseBatch b,int slot){return File.Exists(ReceiptPath(b,slot))||File.Exists(ImagePath(b,slot))||File.Exists(Ticket(b,slot));}
    internal int[] Received(ApiResponseBatch b){Validate(b);return Enumerable.Range(1,b.deliveries.Length).Where(i=>Valid(b,i)).ToArray();}
    internal long LocalBytes(ApiResponseBatch b){
        // Only count this batch's known files, never scan the user's output directory.
        long total=0;
        try{
            var dir=Assets(b);
            foreach(string name in new[]{"reference.txt","mask.txt"}.Concat(Enumerable.Range(1,b.deliveries.Length).Select(i=>"slot-"+i+".image"))){
                var file=new FileInfo(Path.Combine(dir,name));if(file.Exists)total+=file.Length;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return total;
    }
    internal Dictionary<string,object> View(ApiResponseBatch b,string[] availableResults){
        var received=Received(b);var saved=Enumerable.Range(1,b.deliveries.Length).Where(slot=>availableResults.Contains(b.batchId+":"+slot)).ToArray();
        var downloads=Downloads(b).Except(saved).ToArray();
        var damaged=Enumerable.Range(1,b.deliveries.Length).Except(saved).Except(received).Except(downloads).Where(i=>Exists(b,i)).ToArray();
        return new Dictionary<string,object>{{"damaged",damaged.Length},{"downloads",downloads.Length},{"requestId",b.batchId},{"created",b.created},{"count",b.deliveries.Length},{"received",received.Length},{"saved",saved.Length},{"recoverable",downloads.Length+received.Count(slot=>!saved.Contains(slot))}};
    }
    internal string Image(ApiResponseBatch b,int slot){var r=Receipt(b,slot);byte[] bytes=File.ReadAllBytes(ImagePath(b,slot));if(Hash(bytes)!=r.sha256)throw new IOException("本地原图校验失败，未合成或重新生成。");return ApiClient.DataUrl(bytes);}
    internal Dictionary<string,object> Delivery(ApiResponseBatch b,int slot){
        Slot(b,slot);var d=Json.Object(Json.Encode(b.deliveries[slot-1]));
        foreach(string name in new[]{"reference","mask"}){byte[] bytes=File.ReadAllBytes(Path.Combine(Assets(b),name+".txt"));if(Hash(bytes)!=(name=="reference"?b.referenceHash:b.maskHash))throw new IOException("原画面或蒙版快照校验失败。");d[name]=System.Text.Encoding.UTF8.GetString(bytes);}
        return d;
    }
    internal ApiResponseBatch[] Batches(List<string> errors=null){
        if(!Directory.Exists(root))return new ApiResponseBatch[0];
        // Never scan arbitrary output trees, infer an ID, or query an API.
        var list=new List<ApiResponseBatch>();
        foreach(string path in Directory.GetFiles(root,"*.json")){
            try{var b=Load(Path.GetFileNameWithoutExtension(path));if(Enumerable.Range(1,b.deliveries.Length).Any(i=>Exists(b,i)))list.Add(b);}
            catch(Exception e){
                if(!(e is IOException) && !(e is UnauthorizedAccessException) && !(e is ArgumentException) && !(e is InvalidOperationException))throw;
                if(errors!=null)errors.Add("本地记录 "+Path.GetFileName(path)+" 暂不可读；原记录已保留，未重新提交。");
            }
        }
        return list.OrderByDescending(b=>b.created).ToArray();
    }
}
public sealed partial class FillBar {
    async Task RecoverApiResponses(ApiResponseJournal store,ApiResponseBatch batch,CancellationToken token,List<string> errors){
        currentBatchId=batch.batchId;batchTotal=batch.deliveries.Length;batchSaved=results.Count(r=>Json.Str(r.Meta,"batchId")==batch.batchId && ResultAvailable(r));generationProgress.Start(batchTotal);
        foreach(int slot in await Task.Run(()=>store.Downloads(batch),token)){
            if(results.Any(r=>Json.Str(r.Meta,"batchId")==batch.batchId && Json.Str(r.Meta,"variant")==slot.ToString() && ResultAvailable(r)))continue;
            try{await store.ResumeDownload(batch,slot,api,token);}
            catch(OperationCanceledException){throw;}catch(Exception){errors.Add("方案 "+slot+" 下载未完成，请检查网络或链接有效期。未重新生成。");}
        }
        foreach(int slot in await Task.Run(()=>store.Received(batch),token)){
            token.ThrowIfCancellationRequested();
            // A usable final result needs no original input/receipt re-read.
            // Detached output disks or a damaged old receipt must not make an
            // already saved sibling disappear, nor prevent another recovery.
            if(results.Any(r=>Json.Str(r.Meta,"batchId")==batch.batchId && Json.Str(r.Meta,"variant")==slot.ToString() && ResultAvailable(r)))continue;
            try{var d=await Task.Run(()=>store.Delivery(batch,slot),token);string image=await Task.Run(()=>store.Image(batch,slot),token);await DeliverGenerated(slot,new[]{image},token,d);}
            catch(OperationCanceledException){throw;}catch(Exception e){errors.Add("方案 "+slot+"："+e.Message);}
        }
    }
}
}
