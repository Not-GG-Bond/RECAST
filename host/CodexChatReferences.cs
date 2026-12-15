using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace PSAICanvas {
public sealed class ChatReference {
    public int number {get;set;}
    public string file {get;set;}
    public string name {get;set;}
    public string source {get;set;}
    public bool pinned {get;set;}
}
public sealed partial class CodexChatSession {
    ChatReference[] referenceContext=new ChatReference[0];
    bool referenceMappingMismatch;
    readonly Dictionary<string,string> referenceDigests=new Dictionary<string,string>();
    static ChatReference CopyReference(ChatReference value){return new ChatReference{number=value.number,file=value.file,name=value.name,source=value.source,pinned=value.pinned};}
    static ChatReference[] ReadReferences(Dictionary<string,object> data,string key){
        if(!data.ContainsKey(key))return null;
        var result=new List<ChatReference>();
        foreach(var item in Json.Array(data,key).OfType<Dictionary<string,object>>()){
            int number;if(!int.TryParse(Json.Str(item,"number"),out number) || number<1 || number>9999)throw new Exception("对话参考图编号无效。");
            string file=Json.Str(item,"file");ValidateReferenceFile(file);
            if(result.Any(r=>r.number==number))throw new Exception("对话参考图编号重复。");
            result.Add(new ChatReference{number=number,file=file,name=Json.Str(item,"name","图片"),source=Json.Str(item,"source","upload"),pinned=Json.Bool(item,"pinned")});
        }
        return result.OrderBy(r=>r.number).ToArray();
    }
    static void ValidateReferenceFile(string name){if(string.IsNullOrEmpty(name) || Path.GetFileName(name)!=name || name.Contains(":"))throw new Exception("对话参考图路径无效。");}
    string ReferencePath(string name){ValidateReferenceFile(name);return Path.Combine(folder,"chat-attachments",name);}
    string ReferenceDigest(string name){
        string digest;if(referenceDigests.TryGetValue(name,out digest))return digest;
        string path=ReferencePath(name);if(!File.Exists(path) || new FileInfo(path).Length>30L*1024*1024)return "";
        using(var sha=SHA256.Create())using(var stream=File.OpenRead(path))digest=Convert.ToBase64String(sha.ComputeHash(stream));
        referenceDigests[name]=digest;return digest;
    }
    bool SameReference(ChatReference left,ChatReference right){
        if(left.file==right.file)return true;
        // A repeated upload of the original card must not create a second card.
        if(left.name!=right.name)return false;
        string digest=ReferenceDigest(left.file);return digest.Length>0 && digest==ReferenceDigest(right.file);
    }
    ChatReference[] MergeReferences(ChatReference[] previous,ChatReference[] incoming,bool deduplicate=false){
        var pinned=previous.Where(r=>r.pinned).Select(CopyReference).ToList();
        var remaining=incoming.Where(r=>!deduplicate || !pinned.Any(p=>SameReference(p,r))).Select(CopyReference).ToArray();
        int number=1;
        foreach(var item in remaining){while(pinned.Any(p=>p.number==number))number++;item.number=number++;pinned.Add(item);}
        return pinned.OrderBy(r=>r.number).ToArray();
    }
    static ChatReference[] ApplyReferenceUnpins(ChatReference[] context,string text){
        var result=context.Select(CopyReference).ToArray();
        foreach(var directive in ChatGenerationContent.PinDirectives(text).Where(d=>!d.Pinned))foreach(var item in result.Where(r=>directive.Number==0 || r.number==directive.Number))item.pinned=false;
        return result;
    }
    static ChatReference[] ApplyReferencePins(ChatReference[] context,string text,bool strict){
        var result=context.Select(CopyReference).ToArray();
        foreach(var directive in ChatGenerationContent.PinDirectives(text)){
            if(directive.Number==0){foreach(var item in result)item.pinned=false;continue;}
            var reference=result.FirstOrDefault(r=>r.number==directive.Number);
            if(reference==null){if(strict)throw new Exception("找不到要固定的图"+directive.Number+"，请先添加对应图片。");continue;}
            reference.pinned=directive.Pinned;
        }
        return result;
    }
    ChatReference[] ResolveReferences(int end,out bool mismatch){
        var context=new ChatReference[0];mismatch=false;
        foreach(var message in messages.Take(end)){
            if(message.role!="user")continue;
            if(message.referenceContext!=null){context=message.referenceContext.Select(CopyReference).ToArray();mismatch=false;continue;}
            var files=message.imageFiles??new string[0];
            if(files.Length>0){
                var incoming=files.Select((file,i)=>new ChatReference{number=i+1,file=file,name=message.images!=null && i<message.images.Length?message.images[i]:"图片",source=message.imageSources!=null && i<message.imageSources.Length?message.imageSources[i]:"upload"}).ToArray();
                context=MergeReferences(ApplyReferenceUnpins(context,message.text),incoming,true);
                mismatch=context.Length!=incoming.Length || context.Where((r,i)=>i>=incoming.Length || !SameReference(r,incoming[i]) || r.number!=i+1).Any();
            }
            context=ApplyReferencePins(context,message.text,false);
        }
        return context;
    }
    void LoadReferenceContext(Dictionary<string,object> saved){
        referenceContext=ReadReferences(saved,"referenceContext");
        if(referenceContext==null)referenceContext=ResolveReferences(messages.Count,out referenceMappingMismatch);
        else referenceMappingMismatch=Json.Bool(saved,"referenceMappingMismatch");
    }
    string ReferenceVersion(){return string.Join("|",referenceContext.Where(r=>r.pinned).Select(r=>r.number+":"+r.file));}
    object[] FixedReferencePreviews(){
        return referenceContext.Where(r=>r.pinned).Select(r=>{
            var preview=Previews(new ChatMessage{images=new[]{r.name},imageFiles=new[]{r.file}}).FirstOrDefault();
            var image=preview==null?new Dictionary<string,object>():Json.Object(Json.Encode(preview));
            image["name"]=r.name;image["mentionId"]=r.number;image["referenceFile"]=r.file;image["source"]="fixed";
            string path=ReferencePath(r.file);image["bytes"]=File.Exists(path)?new FileInfo(path).Length:0;
            return (object)image;
        }).ToArray();
    }
    public void UnpinReference(int number,string file){
        if(busy)throw new Exception("请在当前回复完成后取消固定参考图。");
        if(!referenceContext.Any(r=>r.pinned && r.number==number && r.file==file))throw new Exception("固定参考图已变化，请重试。");
        referenceContext=referenceContext.Select(CopyReference).ToArray();referenceContext.First(r=>r.number==number).pinned=false;Save();Update();
    }
    public string PreviewFixedReference(string file,out string name){
        var reference=referenceContext.FirstOrDefault(r=>r.pinned && r.file==file);if(reference==null)throw new Exception("固定参考图已变化。");
        string path=ReferencePath(file);if(!File.Exists(path) || new FileInfo(path).Length>30L*1024*1024)throw new Exception("固定参考图原图缺失或过大，请重新添加。");
        name=reference.name;return ApiClient.ReferenceUrl(File.ReadAllBytes(path));
    }
    string ReferenceInstructions(ChatReference[] context,bool hasImages){
        if(context.Length==0)return "";
        return "【插件核验的参考图映射】"+(hasImages?"本轮实际附图按下列图号标记，图号可能不连续。":"本轮没有新附图，继续使用最近一组图片及下列图号。")+"\n"+
            string.Join("\n",context.Select(r=>"图"+r.number+"："+r.name+(r.pinned?"（固定参考图；文件身份已绑定，不能用新上传的其他图替代）":"")))+
            "\n固定图号已预留，其他新图顺延。以上是实际文件映射；生图参考与分析参考必须按此映射列出，不能沿用旧轮次中的其他图片身份。未标固定的图不得自行称为固定产品卡。";
    }
}
}
