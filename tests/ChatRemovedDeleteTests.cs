using System;
using System.IO;
using PSAICanvas;

// Isolated profile only. No Codex connection, windows or live account actions.
class ChatRemovedDeleteTests {
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    static void Reject(Action action,string message){bool rejected=false;try{action();}catch{rejected=true;}Check(rejected,message);}
    static void Main(string[] args){try{
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
        using(var session=new CodexChatSession(folder,action=>action())){
            session.SetDraft("保留的活动草稿");string first=session.ConversationId;session.NewConversation();
            string active=session.ConversationId;session.SetDraft("当前未发送");
            Reject(()=>session.DeleteRemovedConversation(first),"normal history cannot be permanently deleted");
            Reject(()=>session.DeleteRemovedConversation(active),"current conversation cannot be deleted");
            session.RemoveConversation(first);
            Check(Json.Array(Json.Object(Json.Encode(session.View())),"removedConversations").Length==1,"removed history remains recoverable before confirmation");
            session.RestoreConversation(first);session.SwitchConversation(first);
            Check(Json.Str(Json.Object(Json.Encode(session.View())),"draft")=="保留的活动草稿","restore retains the removed draft");
            session.SwitchConversation(active);session.RemoveConversation(first);
            string attachments=Path.Combine(folder,"chat-attachments");Directory.CreateDirectory(attachments);File.WriteAllText(Path.Combine(attachments,"shared.png"),"shared fixture");
            session.DeleteRemovedConversation(first);
            Check(!File.Exists(Path.Combine(folder,"chat-history",first+".json")) && !File.Exists(Path.Combine(folder,"chat-drafts",first+".json")),"confirmed local delete removes only the target transcript and draft");
            Check(File.Exists(Path.Combine(attachments,"shared.png")) && session.ConversationId==active && Json.Str(Json.Object(Json.Encode(session.View())),"draft")=="当前未发送","shared attachments and active conversation are untouched");
            Check(Json.Array(Json.Object(Json.Encode(session.View())),"removedConversations").Length==0,"deleted item leaves recently deleted");
            Reject(()=>session.DeleteRemovedConversation("../chat"),"invalid target cannot traverse the profile");
        }
        Console.WriteLine("LIMIT: local storage test only; no remote Codex deletion.");
    }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
