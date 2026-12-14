using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PSAICanvas {
public sealed class ChatPromptTransfer {
    public string Prompt {get;private set;}
    public object[] References {get;private set;}
    public ChatPromptTransfer(string prompt,object[] references){Prompt=prompt;References=references;}
}
public sealed partial class CodexChatSession {
    string conversationId=Guid.NewGuid().ToString("N"),conversationUpdated="";
    object[] draftImages=new object[0];
    Dictionary<string,object>[] historyCache;
    public string ConversationId {get{return conversationId;}}
    static bool ValidConversationId(string id){return id!=null && Regex.IsMatch(id,@"\A[a-zA-Z0-9-]{1,128}\z");}
    static void WriteJson(string path,object data){
        Directory.CreateDirectory(Path.GetDirectoryName(path));string temp=path+".tmp";
        File.WriteAllText(temp,Json.Encode(data),new UTF8Encoding(false));
        Json.CommitFile(temp,path);
    }
    static List<ChatMessage> ReadMessages(Dictionary<string,object> saved){
        return Json.Array(saved,"messages").OfType<Dictionary<string,object>>().Where(m=>new[]{"user","assistant"}.Contains(Json.Str(m,"role"))).Select(m=>new ChatMessage{
            creationRequest=Json.Str(m,"creationRequest"),creationScene=Json.Str(m,"creationScene"),creationVersion=Json.Str(m,"creationVersion"),id=Json.Str(m,"id"),role=Json.Str(m,"role"),text=Json.Str(m,"text"),images=Json.Array(m,"images").Select(Convert.ToString).ToArray(),
            imageFiles=Json.Array(m,"imageFiles").Select(Convert.ToString).ToArray(),imageSources=Json.Array(m,"imageSources").Select(Convert.ToString).ToArray(),skills=Json.Array(m,"skills").Select(Convert.ToString).ToArray(),activity=ReadActivity(m),imageNumbers=Json.Array(m,"imageNumbers").Select(Convert.ToInt32).ToArray(),referenceContext=m.ContainsKey("referenceContext") && m["referenceContext"]!=null?ReadReferences(m,"referenceContext"):null
        }).ToList();
    }
    static object[] NormalizeDraftImages(object[] values){
        var result=new List<object>();long total=0;bool canvas=false;
        foreach(var raw in values){
            var image=raw as Dictionary<string,object>;if(image==null)throw new Exception("对话附图无效。");
            string data=Json.Str(image,"dataUrl"),source=Json.Str(image,"source","upload");int bytes=ApiClient.ValidateReferenceImage(data);total+=bytes;
            if(bytes>12*1024*1024 || total>32L*1024*1024)throw new Exception("单张对话附图不能超过 12 MB，合计不能超过 32 MB。");
            if(source!="canvas")source="upload";if(source=="canvas" && canvas)throw new Exception("只能添加一张当前画面快照。");canvas|=source=="canvas";
            result.Add(new Dictionary<string,object>{{"name",Path.GetFileName(Json.Str(image,"name","图片"))},{"dataUrl",data},{"source",source},{"bytes",bytes},{"width",Json.Str(image,"width","0")},{"height",Json.Str(image,"height","0")}});
        }
        return result.ToArray();
    }
    string DraftImagesPath(string id){return Path.Combine(folder,"chat-drafts",id+".json");}
    object[] LoadDraftImages(string id){
        string path=DraftImagesPath(id);if(!File.Exists(path))return new object[0];
        if(new FileInfo(path).Length>48L*1024*1024)throw new Exception("对话草稿附图文件过大。");
        return NormalizeDraftImages(Json.Array(Json.Object(File.ReadAllText(path,Encoding.UTF8)),"images"));
    }
    public void SetDraftImages(object[] images){var normalized=NormalizeDraftImages(images);WriteJson(DraftImagesPath(conversationId),new{images=normalized});draftImages=normalized;}
    object SavedConversation(){return new{conversationId=conversationId,updatedAt=conversationUpdated,threadId=threadId,model=model,effort=effort,executable=executable,draft=draft,selectedSkill=selectedSkill,messages=messages,referenceContext=referenceContext,referenceMappingMismatch=referenceMappingMismatch};}
    static string ConversationTitle(IEnumerable<ChatMessage> entries,string fallback){
        string title=entries.Where(m=>m.role=="user").Select(m=>m.text).FirstOrDefault(s=>!string.IsNullOrWhiteSpace(s))??fallback;
        title=Regex.Replace(title??"",@"\s+"," ").Trim();return title.Length==0?"新对话":title.Substring(0,Math.Min(50,title.Length));
    }
    static string[] HistoryFiles(string directory){
        try{return Directory.Exists(directory)?Directory.GetFiles(directory,"*.json"):new string[0];}
        catch(IOException){return new string[0];}catch(UnauthorizedAccessException){return new string[0];}
    }
    static string ConversationPreview(IEnumerable<ChatMessage> entries,string fallback){
        string text=entries.Select(m=>m.text).LastOrDefault(s=>!string.IsNullOrWhiteSpace(s))??fallback;
        text=Regex.Replace(text??"",@"\s+"," ").Trim();return text.Substring(0,Math.Min(100,text.Length));
    }
    bool HasSavedCreation(string id){
        string path=Path.Combine(folder,"creation",id+".json");
        try{if(!ValidConversationId(id) || !File.Exists(path) || new FileInfo(path).Length>160L*1024*1024)return false;
            var saved=Json.Object(File.ReadAllText(path,Encoding.UTF8));if(saved==null)return false;string current=Json.Str(saved,"current");
            return current.Length>0 && Json.Array(saved,"scenes").OfType<Dictionary<string,object>>().Any(s=>Json.Str(s,"id")==current);
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}
    }
    object[] ConversationList(bool removed=false){
        if(historyCache==null){
            var entries=new List<Dictionary<string,object>>();string history=Path.Combine(folder,"chat-history");
            foreach(string file in HistoryFiles(history)){
                try{
                    string id=Path.GetFileNameWithoutExtension(file);if(!ValidConversationId(id) || new FileInfo(file).Length>160L*1024*1024)continue;
                    var saved=Json.Object(File.ReadAllText(file,Encoding.UTF8));if(saved==null)continue;var loaded=ReadMessages(saved);
                    entries.Add(new Dictionary<string,object>{{"id",id},{"title",ConversationTitle(loaded,Json.Str(saved,"draft"))},{"preview",ConversationPreview(loaded,Json.Str(saved,"draft"))},{"updatedAt",Json.Str(saved,"updatedAt",File.GetLastWriteTimeUtc(file).ToString("o"))}});
                }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
            }
            // Older releases saved creation-only projects without a chat archive.
            // Expose those existing records without rewriting their project data.
            foreach(string file in HistoryFiles(Path.Combine(folder,"creation"))){
                string id=Path.GetFileNameWithoutExtension(file);if(entries.Any(e=>Json.Str(e,"id")==id) || !HasSavedCreation(id))continue;
                entries.Add(new Dictionary<string,object>{{"id",id},{"title","未命名创作"},{"preview","已保存的创作"},{"updatedAt",File.GetLastWriteTimeUtc(file).ToString("o")}});
            }
            historyCache=entries.ToArray();
        }
        var current=new Dictionary<string,object>{{"id",conversationId},{"title",ConversationTitle(messages,draft)},{"preview",ConversationPreview(messages,draft)},{"updatedAt",conversationUpdated}};
        var navigation=ReadNavigation();
        return historyCache.Where(e=>Json.Str(e,"id")!=conversationId).Concat(new[]{current}).Where(e=>NavigationRemoved(navigation,Json.Str(e,"id"))==removed).Select(e=>NavigationEntry(navigation,e)).OrderByDescending(e=>Json.Str(e,"updatedAt"),StringComparer.Ordinal).Cast<object>().ToArray();
    }
    void ArchiveConversation(){
        if(messages.Count==0 && string.IsNullOrEmpty(draft) && draftImages.Length==0 && referenceContext.Length==0 && !HasSavedCreation(conversationId))return;
        Save();WriteJson(Path.Combine(folder,"chat-history",conversationId+".json"),SavedConversation());historyCache=null;
    }
    public void SwitchConversation(string id){
        if(busy)throw new Exception("请先停止当前回复，再切换对话。");
        if(id==conversationId)return;
        if(!ValidConversationId(id))throw new Exception("对话编号无效。");
        string path=Path.Combine(folder,"chat-history",id+".json");
        bool archiveExists=File.Exists(path);
        if(archiveExists?new FileInfo(path).Length>160L*1024*1024:!HasSavedCreation(id))throw new Exception("找不到这段对话，或记录文件过大。");
        // Validate the destination before saving or replacing the active conversation.
        var saved=archiveExists?Json.Object(File.ReadAllText(path,Encoding.UTF8)):new Dictionary<string,object>();if(saved==null)throw new Exception("对话记录无效。");
        var loaded=ReadMessages(saved);var loadedImages=LoadDraftImages(id);ReadReferences(saved,"referenceContext");
        ArchiveConversation();conversationId=id;conversationUpdated=Json.Str(saved,"updatedAt");
        threadId=Json.Str(saved,"threadId");turnId="";resumed=false;stopping=false;interruptSent=false;draft=Json.Str(saved,"draft");selectedSkill=Json.Str(saved,"selectedSkill");
        model=Json.Str(saved,"model",model);effort=Json.Str(saved,"effort",effort);if(connected)NormalizeModel();NormalizeMenuSelection();draftImages=loadedImages;
        messages.Clear();messages.AddRange(loaded);LoadReferenceContext(saved);previewCache.Clear();Save();Update(connected?"已切换对话 · 可以继续聊天":"请连接本机 Codex");
    }
    public ChatPromptTransfer Transfer(string messageId,string selectedText){
        string prompt=Prompt(messageId,selectedText);int at=messages.FindIndex(m=>m.id==messageId && m.role=="assistant");
        ChatMessage source=null;int sourceIndex=-1;
        for(int i=at-1;i>=0;i--){var item=messages[i];if(item.role=="user" && ((item.imageFiles??new string[0]).Length>0 || (item.images??new string[0]).Length>0)){source=item;sourceIndex=i;break;}}
        if(source==null)return new ChatPromptTransfer(prompt,null);
        bool mismatch;var context=ResolveReferences(at,out mismatch);
        if(mismatch)throw new Exception("这条旧回复使用了错误的固定图号映射。请在对话中重新发送要求，核对图2产品卡后再生图。");
        var files=source.imageFiles??new string[0];if(files.Length==0 || files.Length!=(source.images??new string[0]).Length)throw new Exception("这段对话的原始参考图不完整，请重新添加后再生图。");
        int count=context.Length==0?0:context.Max(r=>r.number);
        int[] chosen=ChatGenerationContent.References(count,messages[at].text,messages.Skip(sourceIndex).Take(at-sourceIndex).Where(m=>m.role=="user").Select(m=>m.text),selectedText,context.Where(r=>r.pinned).Select(r=>r.number).ToArray(),context.Select(r=>r.number).ToArray());
        prompt=ChatGenerationContent.Remap(prompt,chosen,count);
        var references=new List<object>();long total=0;
        foreach(int originalNumber in chosen){var reference=context.First(r=>r.number==originalNumber);
            string name=reference.file;if(string.IsNullOrEmpty(name) || Path.GetFileName(name)!=name || name.Contains(":"))throw new Exception("对话参考图路径无效。");
            string file=Path.Combine(folder,"chat-attachments",name);
            if(!File.Exists(file) || new FileInfo(file).Length>12L*1024*1024)throw new Exception("对话参考图缺失或过大，请重新添加：图"+originalNumber);
            byte[] body=File.ReadAllBytes(file);total+=body.Length;if(total>32L*1024*1024)throw new Exception("对话参考图合计不能超过 32 MB。");
            string data=ApiClient.ReferenceUrl(body);
            int width,height;using(var stream=new MemoryStream(body))using(var image=Image.FromStream(stream)){width=image.Width;height=image.Height;}
            references.Add(new{name=reference.name,dataUrl=data,role="auto",note="",mentionId=references.Count+1,source=reference.source=="canvas" && !reference.pinned?"canvas":"upload",width=width,height=height,bytes=body.Length});
        }
        return new ChatPromptTransfer(prompt,references.ToArray());
    }
    public string PreviewImage(string messageId,int index,out string imageName){
        var message=messages.FirstOrDefault(m=>m.id==messageId);var files=message==null?new string[0]:message.imageFiles??new string[0];
        if(index<0 || index>=files.Length)throw new Exception("找不到这张对话图片。");
        string name=files[index];if(string.IsNullOrEmpty(name) || Path.GetFileName(name)!=name || name.Contains(":"))throw new Exception("对话图片路径无效。");
        string file=Path.Combine(folder,"chat-attachments",name);if(!File.Exists(file) || new FileInfo(file).Length>12L*1024*1024)throw new Exception("对话原图已丢失或过大，请重新添加。");
        imageName=message.images!=null && index<message.images.Length?message.images[index]:"图"+(index+1);
        return ApiClient.ReferenceUrl(File.ReadAllBytes(file));
    }
}
}
