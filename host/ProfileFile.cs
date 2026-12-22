using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PSAICanvas {
// A single current-user encrypted checkpoint per file. Only the primary write
// is a commit: a failed checkpoint must never roll back a committed credential.
internal sealed class ProfileFile<T> where T:class {
    readonly string path,backup;
    readonly Func<string,T> parse;
    readonly Action<string,string> write;
    readonly Action<string> report;
    readonly byte[] purpose;
    readonly Predicate<T> empty;
    bool writable;
    public bool Recovered {get;private set;}
    public bool Blocked {get{return !writable;}}
    public ProfileFile(string path,Func<string,T> parse,Action<string,string> write,Action<string> report,Predicate<T> empty=null){
        this.empty=empty;
        this.path=path;this.parse=parse;this.write=write;this.report=report;
        backup=path+".bak";purpose=Encoding.UTF8.GetBytes("RECAST/1/"+Path.GetFileName(path));
    }
    void Log(string operation,Exception error){
        // Logging must not change the result of a committed save.
        try{report(Path.GetFileName(path)+" "+operation+(error==null?"":" "+SafeLog.Error(error)));}catch(Exception){}
    }
    void Checkpoint(string text){
        try{
            byte[] encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(text),purpose,DataProtectionScope.CurrentUser);
            FillBar.AtomicCommit(backup,temp=>File.WriteAllBytes(temp,encrypted));
        }catch(Exception error){Log("backup-failed",error);}
    }
    public T Load(T fallback,Action<T> onRecovery){
        writable=false;Recovered=false;
        string text=null;
        try{text=File.ReadAllText(path,new UTF8Encoding(false,true));}
        catch(FileNotFoundException){}
        catch(DecoderFallbackException){text="";}
        catch(Exception error){Log("read-blocked",error);return fallback;}
        bool blank=false;
        if(text!=null){
            T value=null;
            try{value=parse(text);}
            catch(OutOfMemoryException){throw;}
            catch(Exception error){Log("invalid-primary",error);}
            blank=value!=null && empty!=null && empty(value);
            if(value!=null && !blank){
                writable=true;
                if(!File.Exists(backup))Checkpoint(text);
                return value;
            }
        }
        byte[] encoded;
        try{encoded=File.ReadAllBytes(backup);}
        catch(FileNotFoundException){writable=text==null || blank;if(!writable)Log("no-backup",null);return fallback;}
        catch(Exception error){Log("backup-read-failed",error);return fallback;}
        try{
            var bytes=ProtectedData.Unprotect(encoded,purpose,DataProtectionScope.CurrentUser);
            T restored=parse(Encoding.UTF8.GetString(bytes));
            if(restored==null || (empty!=null && empty(restored)))throw new InvalidDataException();
            onRecovery(restored);
            // Keep the unreadable primary until a repaired copy can be committed.
            if(text!=null)File.Copy(path,path+".damaged-"+Guid.NewGuid().ToString("N"));
            string repaired=Json.Encode(restored);
            write(path,repaired);writable=true;Recovered=true;
            Checkpoint(repaired);Log("restored",null);return restored;
        }catch(Exception error){Log("restore-failed",error);return fallback;}
    }
    public void RequireWritable(){
        if(!writable)throw new IOException(Path.GetFileName(path)+" 无法读取，已保留原文件。请检查文件权限或恢复备份后重启插件。");
    }
    public void Save(T value){
        RequireWritable();
        if(value==null || (empty!=null && empty(value)))throw new InvalidDataException();
        Commit(Json.Encode(value));
    }
    public void SaveChecked(string text){
        RequireWritable();
        T value=parse(text);
        if(value==null || (empty!=null && empty(value)))throw new InvalidDataException();
        Commit(text);
    }
    void Commit(string text){
        try{write(path,text);}catch(Exception error){Log("write-failed",error);throw;}
        Checkpoint(text);
    }
}
internal static class ProfileData {
    internal static Dictionary<string,object> Settings(string text){
        var data=Json.Object(text);
        if(data==null || data.ContainsKey("apiKey") || string.IsNullOrWhiteSpace(Json.Str(data,"imageModel")) || string.IsNullOrWhiteSpace(Json.Str(data,"baseUrl")))throw new InvalidDataException();
        foreach(var key in new[]{"imageModel","baseUrl","generationChannel","imageProtocol"})if(data.ContainsKey(key) && !(data[key] is string))throw new InvalidDataException();
        string channel=Json.Str(data,"generationChannel","api");
        if(channel!="api" && channel!="flowith" && channel!="designflow")throw new InvalidDataException();
        Json.Bool(data,"remember");
        ApiClient.ValidateSettings(data);
        return data;
    }
    internal static void RecoverSettings(Dictionary<string,object> data){data["remember"]=false;}
    internal static List<FillResult> History(string text){
        bool damaged;
        return ReadHistory(text,out damaged);
    }
    internal static List<FillResult> ReadHistory(string text,out bool damaged){
        var serializer=Json.Serializer();var rows=serializer.Deserialize<object[]>(text);
        if(rows==null)throw new InvalidDataException();
        var ids=new Dictionary<string,FillResult>();var items=new List<FillResult>();damaged=false;
        foreach(var row in rows){
            try{
                var item=serializer.ConvertToType<FillResult>(row);
                if(item==null || item.Meta==null || string.IsNullOrWhiteSpace(item.Id))throw new InvalidDataException();
                ResultStorage.PathFor("outputs",item);
                int n;
                FillResult duplicate;
                if(ids.TryGetValue(item.Id,out duplicate)){
                    if(duplicate.Pending || PendingPlacement.Paused(duplicate))PendingPlacement.Stop(duplicate,"needs-review");
                    throw new InvalidDataException();
                }
                if((item.Pending || PendingPlacement.Paused(item)) && !PendingPlacement.ValidTarget(item)){
                    PendingPlacement.Stop(item,"needs-review");damaged=true;
                }
                foreach(var key in new[]{"docWidth","docHeight","variant","variantCount","layerId"}){
                    if(!item.Meta.ContainsKey(key))continue;
                    if(!int.TryParse(Json.Str(item.Meta,key),out n))throw new InvalidDataException();
                    item.Meta[key]=n;
                }
                if(item.Pending)item.Meta["docId"]=Convert.ToInt32(item.Meta["docId"]);
                Json.Bool(item.Meta,"placementStarted");Json.Bool(item.Meta,"creationFilled");
                ids.Add(item.Id,item);
                items.Add(item);
            }catch(OutOfMemoryException){throw;}catch(Exception){damaged=true;}
        }
        if(damaged && items.Count==0)throw new InvalidDataException();
        // Only restoring a stale checkpoint suspends the entire queue. A bad
        // row in the live primary must not suppress unrelated pending results.
        return items;
    }
    internal static void RecoverHistory(List<FillResult> items){
        // A stale checkpoint cannot prove that PS has not yet placed a patch.
        foreach(var item in items)if(item.Pending){
            item.Pending=false;item.Selected=false;item.Meta["placementState"]=PendingPlacement.Closed;
        }
    }
}
internal static class SafeLog {
    internal static string Error(Exception error){
        if(error==null)return "未知错误";
        var parts=new List<string>();
        for(Exception current=error;current!=null && parts.Count<3;current=current.InnerException){
            string message=(current.Message??"").Replace("\r"," ").Replace("\n"," ").Trim();
            message=Regex.Replace(message,@"(?i)(api[-_ ]?key|authorization|bearer|token|secret|password)\s*[:=]\s*[^\s,;]+","$1=[已隐藏]");
            message=Regex.Replace(message,@"\b[A-Z0-9_]{12,}\b","[已隐藏]");
            message=Regex.Replace(message,@"(?i)\bsk-[a-z0-9_-]{10,}","[已隐藏]");
            if(message.Length>220)message=message.Substring(0,220)+"…";
            string item=current.GetType().Name+" 0x"+current.HResult.ToString("X8");
            if(message.Length>0)item+="："+message;
            parts.Add(item);
        }
        return string.Join(" <- ",parts);
    }
    internal static string Normalization(string id,string phase,object detail){
        Guid operation;
        if(!Guid.TryParseExact(id,"N",out operation))id="-";
        switch(phase){
            case "send":case "timeout":case "complete":case "ack":case "received":case "image-loaded":case "patch-composed":case "post-normalized":case "error":
            case "processor-cleanup-failed":case "processor-ready":case "late-result-discarded":case "processor-unavailable":case "processor-stop-failed":case "cancel-notification-failed":break;
            default:phase="unknown";break;
        }
        var fields=detail as Dictionary<string,object> ?? Json.Object(Json.Encode(detail));
        var safe=new Dictionary<string,object>();
        foreach(string key in new[]{"time","milliseconds","elapsedMs","imageCount","maskLength","referenceLength","width","height","effectiveWidth","effectiveHeight","pngLength","payloadLength","thread","visible","autoExpand","fullImage"}){
            object v;if(fields.TryGetValue(key,out v) && (v is int || v is long || v is double || v is decimal || v is bool))safe[key]=v;
        }
        if(fields.ContainsKey("error"))safe["failed"]=Json.Str(fields,"error").Length>0;
        string kind=Json.Str(fields,"operation");if(kind=="prepare" || kind=="compose")safe["operation"]=kind;
        return id+" "+phase+" "+Json.Encode(safe);
    }
}
}
