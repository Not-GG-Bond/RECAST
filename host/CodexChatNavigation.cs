using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PSAICanvas {
public sealed partial class CodexChatSession {
    Dictionary<string,object> navigationCache;
    string navigationError="";
    Dictionary<string,object> ReadNavigation(){
        if(navigationCache!=null)return navigationCache;
        string path=Path.Combine(folder,"chat-navigation.json");
        if(!File.Exists(path))return navigationCache=new Dictionary<string,object>();
        try{
            if(new FileInfo(path).Length>4*1024*1024)throw new InvalidDataException();
            var saved=Json.Object(File.ReadAllText(path));
            if(saved==null)throw new InvalidDataException();
            return navigationCache=saved;
        }catch(Exception error){
            if(!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is InvalidOperationException))throw;
            navigationError="对话整理记录暂时无法读取，原聊天和图片仍保留。请关闭插件后恢复 chat-navigation.json 的备份，再重新打开。";
            return navigationCache=new Dictionary<string,object>();
        }
    }
    static Dictionary<string,object> NavigationMeta(Dictionary<string,object> navigation,string id){object raw;return navigation.TryGetValue(id,out raw) && raw is Dictionary<string,object>?(Dictionary<string,object>)raw:new Dictionary<string,object>();}
    static bool NavigationRemoved(Dictionary<string,object> navigation,string id){return Json.Bool(NavigationMeta(navigation,id),"removed");}
    static Dictionary<string,object> NavigationEntry(Dictionary<string,object> navigation,Dictionary<string,object> entry){
        var result=new Dictionary<string,object>(entry);string title=Json.Str(NavigationMeta(navigation,Json.Str(entry,"id")),"title");if(title.Length>0)result["title"]=title;return result;
    }
    void ValidateNavigationTarget(string id){
        if(!ValidConversationId(id))throw new Exception("对话编号无效。");
        if(id!=conversationId && !File.Exists(Path.Combine(folder,"chat-history",id+".json")))throw new Exception("找不到这段对话。");
    }
    void SaveNavigation(string id,string title,bool removed){
        var next=new Dictionary<string,object>(ReadNavigation());var previous=NavigationMeta(next,id);
        if(navigationError.Length>0)throw new IOException(navigationError);
        next[id]=new Dictionary<string,object>{{"title",title??Json.Str(previous,"title")},{"removed",removed}};
        WriteJson(Path.Combine(folder,"chat-navigation.json"),next);navigationCache=next;Update(status);
    }
    public void RenameConversation(string id,string title){
        if(busy)throw new Exception("请先停止当前回复，再整理对话。");ValidateNavigationTarget(id);
        ReadNavigation();if(navigationError.Length>0)throw new IOException(navigationError);
        title=Regex.Replace(title??"",@"\s+"," ").Trim();
        if(title.Length<1 || title.Length>80 || title.Any(char.IsControl))throw new Exception("对话名称需要 1–80 个字符。");
        SaveNavigation(id,title,NavigationRemoved(ReadNavigation(),id));
    }
    public void RemoveConversation(string id){
        if(busy)throw new Exception("请先停止当前回复，再整理对话。");ValidateNavigationTarget(id);
        ReadNavigation();if(navigationError.Length>0)throw new IOException(navigationError);
        // Keep the complete transcript and attachment files. Removal changes
        // navigation only, and can be undone without rebuilding model context.
        bool active=id==conversationId;if(active)ArchiveConversation();
        SaveNavigation(id,null,true);
        if(active)NewConversation();
    }
    public void RestoreConversation(string id){
        if(busy)throw new Exception("请先停止当前回复，再整理对话。");ValidateNavigationTarget(id);SaveNavigation(id,null,false);
    }
    public void DeleteRemovedConversation(string id){
        if(busy)throw new Exception("请先停止当前回复，再整理对话。");ValidateNavigationTarget(id);
        var navigation=ReadNavigation();if(navigationError.Length>0)throw new IOException(navigationError);
        if(id==conversationId || !NavigationRemoved(navigation,id))throw new Exception("只能永久删除最近删除中的对话。");
        // Only the plugin's local transcript/draft are removed. Attachment files
        // may be shared by other conversations, and the Codex account is untouched.
        string transcript=Path.Combine(folder,"chat-history",id+".json"),draftPath=DraftImagesPath(id);
        if(File.Exists(transcript))File.Delete(transcript);
        if(File.Exists(draftPath))File.Delete(draftPath);
        historyCache=null;
        var next=new Dictionary<string,object>(navigation);next.Remove(id);
        WriteJson(Path.Combine(folder,"chat-navigation.json"),next);navigationCache=next;Update(status);
    }
}
}
