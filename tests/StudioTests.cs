using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class StudioTests:Form {
    readonly string root,output; readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    CodexChatSession session; string theme="dark"; int passed;
    protected override bool ShowWithoutActivation{get{return true;}}
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new StudioTests(args));}
    StudioTests(string[] args){root=args[0];output=args[1];ClientSize=new Size(1040,800);StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ShowInTaskbar=false;Controls.Add(web);Load+=async(s,e)=>{try{Storage();await Run();Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");}catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}finally{if(session!=null)session.Dispose();Close();}};}
    void Check(bool value,string text){if(!value)throw new Exception(text);passed++;Console.WriteLine("PASS: "+text);}
    void Reject(Action action,string text){bool rejected=false;try{action();}catch{rejected=true;}Check(rejected,text);}
    static Dictionary<string,object> Obj(object value){return Json.Object(Json.Encode(value));}
    static bool Listed(object view,string key,string id){return Json.Array(Obj(view),key).OfType<Dictionary<string,object>>().Any(x=>Json.Str(x,"id")==id);}
    static void Seed(string folder){Directory.CreateDirectory(Path.Combine(folder,"chat-history"));for(int i=0;i<13;i++){string title=new[]{"不锈钢烤盘 · 柔光精修","厨房场景的自然光方向","这是一段很长的对话标题，需要完整保留但不挤压右侧创作空间","餐桌氛围与道具搭配","产品细节与材质参考","扩展画布，保持原有透视","用更柔和的反射重新打光"}[i%7];File.WriteAllText(Path.Combine(folder,i==0?"chat.json":"chat-history/story-"+i+".json"),Json.Encode(new{conversationId=i==0?"current":"story-"+i,updatedAt=DateTime.UtcNow.AddDays(-i/2).ToString("o"),draft=i==0?"让反射更柔和，保持原有场景。":"",messages=new object[]{new{id="user"+i,role="user",text=title},new{id="reply"+i,role="assistant",text="保留产品轮廓和标识，让长条柔光沿金属表面自然延伸。\n\n### 这次修改的重点\n\n- 保持原有构图与场景\n- 柔化杂乱反光，保留真实材质\n- 使用自然光影，避免过度锐化"}}}));}}
    void Storage(){
        string folder=Path.Combine(output,"storage");Seed(folder);string original=File.ReadAllText(Path.Combine(folder,"chat-history/story-1.json"));
        using(var s=new CodexChatSession(folder,a=>a())){
            Check(Listed(s.View(),"conversations","current"),"A clean profile opens all existing conversations without a navigation index");
            s.RenameConversation("story-1","我的产品精修");s.RemoveConversation("story-1");
            Check(!Listed(s.View(),"conversations","story-1")&&Listed(s.View(),"removedConversations","story-1"),"Removed conversations remain discoverable in Recently Deleted");
            Check(File.ReadAllText(Path.Combine(folder,"chat-history/story-1.json"))==original,"Organizing a conversation preserves its complete transcript");
            s.RestoreConversation("story-1");Check(Listed(s.View(),"conversations","story-1"),"Restore returns a conversation to the normal list");
            Reject(()=>s.RenameConversation("../chat","bad"),"Invalid navigation identifiers cannot address arbitrary files");
            Reject(()=>s.RenameConversation("story-1",new string('x',81)),"Overlong conversation names are rejected without changing history");
            s.SetDraft("需要保留的草稿");s.RemoveConversation("current");
            Check(s.ConversationId!="current"&&Listed(s.View(),"removedConversations","current"),"Removing the active conversation opens a clean draft and keeps the old one recoverable");
            s.RestoreConversation("current");s.SwitchConversation("current");Check(Json.Str(Obj(s.View()),"draft")=="需要保留的草稿","Restoring and reopening recovers the unsent draft");
            string before=s.ConversationId;using(var locked=new FileStream(Path.Combine(folder,"chat-navigation.json"),FileMode.Open,FileAccess.Read,FileShare.None))Reject(()=>s.RemoveConversation(before),"A locked navigation index reports failure rather than silently discarding the active conversation");
            Check(s.ConversationId==before&&Listed(s.View(),"conversations",before),"Failed removal keeps the current conversation selected");
        }
        using(var s=new CodexChatSession(folder,a=>a())){Check(Json.Array(Obj(s.View()),"conversations").OfType<Dictionary<string,object>>().Any(x=>Json.Str(x,"title")=="我的产品精修"),"Renamed titles persist after restarting the plugin");}
        File.WriteAllText(Path.Combine(folder,"chat-navigation.json"),"{broken");
        using(var s=new CodexChatSession(folder,a=>a())){Check(Json.Str(Obj(s.View()),"navigationError").Length>0&&Listed(s.View(),"conversations","current"),"A corrupt navigation index degrades to readable history instead of breaking chat startup");Reject(()=>s.RemoveConversation("current"),"Corrupt navigation data is write protected");Check(File.ReadAllText(Path.Combine(folder,"chat-navigation.json"))=="{broken","Recovery does not overwrite the unreadable original index");}
    }
    object State(){var v=Obj(session.View(true));v["connected"]=true;v["status"]="已连接 · 就绪";v["model"]="gpt-6.1-sol";v["effort"]="high";v["models"]=new[]{new{model="gpt-6.1-sol",displayName="GPT-6.1 Sol",defaultReasoningEffort="medium",supportedReasoningEfforts=new[]{new{reasoningEffort="low"},new{reasoningEffort="medium"},new{reasoningEffort="high"},new{reasoningEffort="ultra"}}}};return v;}
    void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){var message=Json.Object(e.WebMessageAsJson);string command=Json.Str(message,"command");var data=(message.ContainsKey("data") ? message["data"] as Dictionary<string,object> : null) ?? new Dictionary<string,object>();object value=true;try{switch(command){case "ui-init":value=new{appearance="ios",theme=theme};break;case "chat-init":value=State();break;case "chat-draft":session.SetDraft(Json.Str(data,"text"));break;case "chat-rename":session.RenameConversation(Json.Str(data,"conversationId"),Json.Str(data,"title"));value=State();break;case "chat-remove":session.SetDraft(Json.Str(data,"text"));session.SetDraftImages(Json.Array(data,"images"));session.RemoveConversation(Json.Str(data,"conversationId"));value=State();break;case "chat-restore":session.RestoreConversation(Json.Str(data,"conversationId"));value=State();break;case "chat-new":session.SetDraft(Json.Str(data,"text"));session.NewConversation();value=State();break;case "chat-switch":session.SetDraft(Json.Str(data,"text"));session.SwitchConversation(Json.Str(data,"conversationId"));value=State();break;case "ui-theme":theme=Json.Str(data,"theme");web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{uiTheme=theme}));break;}web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(message,"id"),ok=true,value=value}));}catch(Exception error){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(message,"id"),ok=false,error=error.Message}));}}
    async Task<string> Eval(string js){return await web.CoreWebView2.ExecuteScriptAsync(js);}
    async Task Until(string expression){for(int i=0;i<250;i++){if(await Eval("Boolean("+expression+")")=="true")return;await Task.Delay(20);}throw new Exception("Timeout: "+expression+"; "+await Eval("JSON.stringify(uiErrors)"));}
    async Task Assert(string js,string text){Check(await Eval("Boolean("+js+")")=="true",text);}
    async Task Mouse(string selector){var p=Json.Object(await Eval("(()=>{const r=document.querySelector("+Json.Encode(selector)+").getBoundingClientRect();return{x:r.x+r.width/2,y:r.y+r.height/2}})()"));double x=selector=="#sidebar-scrim"?ClientSize.Width-12:Convert.ToDouble(p["x"]),y=Convert.ToDouble(p["y"]);foreach(string type in new[]{"mouseMoved","mousePressed","mouseReleased"})await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type=type,x=x,y=y,button="left",clickCount=1}));await Task.Delay(300);}
    async Task Capture(string name){await Task.Delay(200);using(var file=File.Create(Path.Combine(output,name+".png")))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);}
    async Task Run(){
        string folder=Path.Combine(output,"ui");Seed(folder);session=new CodexChatSession(folder,a=>a());
        await web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null,Path.Combine(output,"webview")));await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.uiErrors=[];addEventListener('error',e=>uiErrors.push(e.message));addEventListener('unhandledrejection',e=>uiErrors.push(String(e.reason))); ");web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);web.CoreWebView2.WebMessageReceived+=Message;web.Source=new Uri("https://ps-ai-canvas.local/chat.html");
        await Until("document.querySelectorAll('.conversation-item').length===13");
        await Assert("document.getElementById('chat-sidebar').hidden && !document.getElementById('chat-content').inert","Conversation starts with the drawer closed");
        await Mouse("#sidebar-toggle");
        await Assert("!document.getElementById('chat-sidebar').hidden&&document.querySelectorAll('.conversation-group').length>=3","The sidebar opens with time groups and thirteen selectable conversations");
        await Assert("(()=>{const a=document.getElementById('chat-sidebar'),b=document.getElementById('chat-content'),r=a.getBoundingClientRect();return a.scrollWidth<=a.clientWidth&&r.left>=0&&r.right<innerWidth&&b.inert&&document.getElementById('sidebar-scrim').getBoundingClientRect().width>=r.right&&document.documentElement.scrollWidth<=innerWidth})()","Wide history drawer fits long conversation titles and shields the underlying conversation");
        await Capture("chat-dark");await Mouse("#sidebar-scrim");await Assert("!document.getElementById('chat-content').inert","Closing history restores the conversation");
        await Mouse("#theme");await Capture("chat-light");await Mouse("#theme");await Mouse("#sidebar-toggle");
        await Mouse(".conversation-more");await Until("!document.getElementById('conversation-menu').hidden");await Capture("conversation-menu");await Mouse("#conversation-rename");await Assert("document.getElementById('chat-layout').inert&&document.activeElement.id==='conversation-name'","Rename opens a focused dialog and prevents interacting with the conversation underneath");
        await Eval("document.getElementById('conversation-name').value='柔光精修 · 已重命名';");await Mouse("#conversation-rename-save");await Until("document.getElementById('conversation-dialog').hidden");await Assert("document.querySelector('.conversation-title').textContent==='柔光精修 · 已重命名'&&!document.getElementById('chat-layout').inert","Saving a title updates the list and active header without replacing the draft");
        await Mouse(".conversation-more");await Mouse("#conversation-remove");await Until("document.querySelectorAll('.conversation-item').length===12");await Mouse("#history-trash");await Assert("document.querySelectorAll('.conversation-restore').length===1","Recently Deleted exposes an explicit recovery action");await Capture("recently-deleted");await Mouse(".conversation-restore");await Until("!document.querySelector('.conversation-restore')");await Mouse("#history-trash");
        await Eval("document.getElementById('history-search').value='厨房';document.getElementById('history-search').dispatchEvent(new Event('input')); ");await Assert("[...document.querySelectorAll('.conversation-title')].every(e=>e.textContent.includes('厨房'))&&document.querySelectorAll('.conversation-item').length>0","Search filters stored conversations while preserving their original titles");
        await Eval("document.getElementById('history-search').value='';document.getElementById('history-search').dispatchEvent(new Event('input'));");
        ClientSize=new Size(520,740);await Task.Delay(280);await Capture("chat-narrow-drawer");await Mouse("#sidebar-scrim");await Assert("document.getElementById('chat-sidebar').inert&&document.getElementById('chat-sidebar').hidden","Clicking outside a narrow sidebar closes it and removes hidden rows from keyboard navigation");await Capture("chat-narrow");await Mouse("#sidebar-toggle");await Assert("!document.getElementById('chat-sidebar').inert","The same sidebar button reopens the drawer");
        await Assert("uiErrors.length===0","Navigation, menus, persistence, themes and drawer interactions finish without script errors");
    }
}
