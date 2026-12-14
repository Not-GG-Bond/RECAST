using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Final-package production WebView, offscreen and isolated. All host replies are fixtures.
class CreationRecordsInterfaceTests:Form {
    readonly string root,output,image;
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    string scene="scene1",conversation="conversation1",selected="v2",draft="",theme="dark";
    bool hasTarget=true;int passes,sends,fills;readonly Dictionary<string,string> drafts=new Dictionary<string,string>();Dictionary<string,object> sent;
    object[] refs,versions;
    protected override bool ShowWithoutActivation {get{return true;}}
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new CreationRecordsInterfaceTests(args[0],args[1]));}
    CreationRecordsInterfaceTests(string path,string evidence){root=Path.GetFullPath(path);output=Path.GetFullPath(evidence);image=Sample();StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ShowInTaskbar=false;ClientSize=new Size(900,720);Controls.Add(web);
        refs=new object[]{new{name="产品参考.png",dataUrl=image,mentionId=1},new{name="布光参考.png",dataUrl=image,mentionId=2}};
        versions=new object[]{Version("v1",false),Version("v2",true)};
        Load+=async delegate{try{await Run();Console.WriteLine("RESULT: "+passes+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}finally{Close();}};
    }
    object Version(string id,bool filled){return new{id=id,image=image,filled=filled,feedback=filled?"1：收窄左侧反光，保留右侧暗部。\n2：减少右侧道具，突出产品轮廓。":"",prompt="棚拍方向"};}
    static string Sample(){using(var b=new Bitmap(640,420))using(var g=Graphics.FromImage(b))using(var m=new MemoryStream()){
        g.Clear(Color.FromArgb(227,222,211));using(var p=new SolidBrush(Color.FromArgb(196,188,171)))g.FillRectangle(p,0,265,640,155);
        using(var p=new SolidBrush(Color.FromArgb(175,165,145)))g.FillEllipse(p,100,292,420,38);
        using(var p=new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(165,145,300,145),Color.FromArgb(89,96,102),Color.White,0f))g.FillRectangle(p,165,175,300,114);
        using(var p=new SolidBrush(Color.FromArgb(190,198,205)))g.FillEllipse(p,165,147,300,65);
        using(var p=new Pen(Color.FromArgb(76,81,88),9)){g.DrawArc(p,132,181,65,54,90,180);g.DrawArc(p,432,181,65,54,-90,180);}
        using(var p=new Pen(Color.White,3))g.DrawEllipse(p,170,151,290,56);
        b.Save(m,ImageFormat.Png);return "data:image/png;base64,"+Convert.ToBase64String(m.ToArray());}}
    object Creation(){return new{sceneId=scene,number=scene=="scene1"?1:2,rules="品牌保持克制；产品结构与标识不变；整页使用柔和棚拍。",busy=false,hasTarget=hasTarget,kind="selection",target="测试产品.psd",selectedVersion=selected,versions=versions,references=refs,scenes=new[]{new{id="scene1",number=1,versions=2},new{id="scene2",number=2,versions=0}},reference=hasTarget?new{dataUrl=image,name="选区引用"}:null};}
    object State(){return new{conversationId=conversation,connected=true,busy=false,status="本地隔离预览",model="fixture",effort="medium",models=new[]{new{model="fixture",displayName="测试模型",defaultReasoningEffort="medium",supportedReasoningEfforts=new[]{new{reasoningEffort="medium"}}}},skills=new object[0],conversations=new object[]{new{id="conversation1",title="拉丝锅具的柔光棚拍",preview="保留金属明暗层次",creationProgress=new{number=1,versions=2}},new{id="conversation2",title="番茄食材的暖光方向",preview="讨论食材摆放",creationProgress=new{number=2,versions=0}},new{id="legacy",title="之前的布光讨论",preview="用侧光保留纹理"}},removedConversations=new[]{new{id="removed",title="已移除的测试记录",preview="原讨论保留"}},draft=draft,draftImages=new object[0],messages=new[]{new{id="user",role="user",text="保留产品结构，讨论一个更简洁的棚拍方向。"},new{id="assistant",role="assistant",text="采用左侧柔光，保留金属明暗层次。结果先在这里预览，选定后再回填PS。"}},creation=Creation()};}
    void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){var m=Json.Object(e.WebMessageAsJson);var data=CodexRpc.GetObject(m,"data")??new Dictionary<string,object>();string cmd=Json.Str(m,"command");object value=true;
        if(cmd=="chat-init")value=State();if(cmd=="ui-init")value=new{appearance="ios",theme=theme};
        if(cmd=="chat-draft"){draft=Json.Str(data,"text");drafts[conversation]=draft;}
        if(cmd=="chat-switch"){drafts[conversation]=Json.Str(data,"text");conversation=Json.Str(data,"conversationId");draft=drafts.ContainsKey(conversation)?drafts[conversation]:"这张的已保存草稿";scene=conversation=="conversation1"?"scene1":"scene2";value=State();}
        if(cmd=="chat-new"){drafts[conversation]=Json.Str(data,"text");conversation="new-record";draft="";scene="scene2";value=State();}
        if(cmd=="chat-send"){sends++;sent=data;}
        if(cmd=="creation-select-version"){selected=Json.Str(data,"versionId");value=Creation();}
        if(cmd=="creation-fill"){fills++;selected=Json.Str(data,"versionId");value=Creation();}
        if(cmd=="creation-next"){scene="scene2";hasTarget=false;selected="";refs=new object[0];versions=new object[0];value=Creation();}
        if(cmd=="creation-rules")value=Creation();
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(m,"id"),ok=true,value=value}));
    }
    async Task<string> Eval(string code){return await web.CoreWebView2.ExecuteScriptAsync(code);}
    async Task Until(string code){for(int i=0;i<250;i++){if(await Eval("Boolean("+code+")")=="true")return;await Task.Delay(20);}throw new Exception("Timeout "+code+" errors="+await Eval("JSON.stringify(uiErrors)"));}
    async Task Check(string code,string label){if(await Eval("Boolean("+code+")")!="true")throw new Exception(label+"; geometry="+await Eval("JSON.stringify({width:innerWidth,height:innerHeight,footer:document.querySelector('footer').getBoundingClientRect().toJSON(),input:document.getElementById('input').getBoundingClientRect().toJSON(),controls:{rect:document.querySelector('.controls').getBoundingClientRect().toJSON(),scroll:document.querySelector('.controls').scrollWidth,children:[...document.querySelector('.controls').children].map(x=>({id:x.id,hidden:x.hidden,rect:x.getBoundingClientRect().toJSON(),display:getComputedStyle(x).display}))},errors:uiErrors})"));passes++;Console.WriteLine("PASS: "+label);}
    async Task ClickElement(string selector){await Eval("document.querySelector("+Json.Encode(selector)+").click()");await Task.Delay(70);}
    async Task Screenshot(string name){await Task.Delay(150);using(var file=File.Create(Path.Combine(output,name)))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);}
    async Task Run(){Directory.CreateDirectory(output);var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(output,"profile"));await web.EnsureCoreWebView2Async(env);web.CoreWebView2.WebMessageReceived+=Message;
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.uiErrors=[];addEventListener('error',e=>uiErrors.push(e.message));addEventListener('unhandledrejection',e=>uiErrors.push(String(e.reason)));window.fixtureImage="+Json.Encode(image)+";");
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);web.Source=new Uri("https://ps-ai-canvas.local/chat.html");
        await Until("document.querySelectorAll('.creation-version').length===2 && !document.getElementById('send').hidden");
        await Check("document.querySelector('meta[name=ai-fill-release]').content==='0.3.138'","Loaded exact final-package version 0.3.138");
        foreach(var size in new[]{new Size(900,720),new Size(480,480)}){
            ClientSize=size;await Eval("document.documentElement.dataset.theme='"+(size.Width==900?"dark":"light")+"'");await Task.Delay(180);
            await Check("document.body.dataset.sidebarOpen==='false' && document.getElementById('sidebar-toggle').getAttribute('aria-label')==='创作记录'","Records default closed at "+size.Width);
            await Eval("window.beforeRect=document.getElementById('chat-content').getBoundingClientRect().toJSON();document.getElementById('creation-content').scrollTop=0");
            await Screenshot("creation-"+size.Width+"x"+size.Height+"-closed.png");
            await ClickElement("#sidebar-toggle");
            await Check("document.body.dataset.sidebarOpen==='true' && document.getElementById('chat-content').inert && document.activeElement.id==='history-search' && !document.getElementById('sidebar-scrim').hidden","Drawer opens, focuses search and protects background at "+size.Width);
            await Check("(()=>{const r=document.getElementById('chat-content').getBoundingClientRect();return Math.abs(r.x-beforeRect.x)<1 && Math.abs(r.width-beforeRect.width)<1 && Math.abs(r.height-beforeRect.height)<1})()","Overlay does not resize main workspace at "+size.Width);
            await Check("document.querySelector('[data-conversation-id=conversation1] .conversation-title').textContent==='拉丝锅具的柔光棚拍' && document.querySelector('[data-conversation-id=conversation1] .conversation-preview').textContent==='第 1 张 · 2 个版本' && document.querySelector('[data-conversation-id=legacy] .conversation-preview').textContent==='用侧光保留纹理'","Actual titles, scene progress and legacy summary at "+size.Width);
            await Screenshot("creation-"+size.Width+"x"+size.Height+"-records.png");
            await Eval("document.getElementById('history-search').value='番茄';document.getElementById('history-search').dispatchEvent(new Event('input'))");
            await Check("document.querySelectorAll('.conversation-item').length===1 && document.querySelector('.conversation-title').textContent==='番茄食材的暖光方向'","Search retained at "+size.Width);
            await Eval("document.getElementById('history-search').value='';document.getElementById('history-search').dispatchEvent(new Event('input'));document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
            await Check("document.body.dataset.sidebarOpen==='false' && !document.getElementById('chat-content').inert && document.activeElement.id==='sidebar-toggle'","Escape closes and returns focus at "+size.Width);
            await ClickElement("#sidebar-toggle");await ClickElement("[data-conversation-id=conversation1]");
            await Check("document.body.dataset.sidebarOpen==='false'","Selecting current record retracts drawer at "+size.Width);
        }
        await Eval("document.getElementById('input').value='当前画面待讨论的草稿';document.getElementById('input').dispatchEvent(new Event('input',{bubbles:true}))");
        await ClickElement("#sidebar-toggle");await ClickElement("[data-conversation-id=conversation2]");await Until("document.getElementById('input').value==='这张的已保存草稿'");
        await Check("document.body.dataset.sidebarOpen==='false' && document.getElementById('creation-scene').textContent.includes('2')","Switch restores saved draft and scene and closes drawer");
        await ClickElement("#sidebar-toggle");await ClickElement("[data-conversation-id=conversation1]");await Until("document.getElementById('input').value==='当前画面待讨论的草稿'");
        await Check("document.body.dataset.sidebarOpen==='false'","Returning restores original draft");
        await ClickElement("#sidebar-toggle");await ClickElement("#history-trash");await Check("document.querySelector('.conversation-title').textContent==='已移除的测试记录' && !!document.querySelector('.conversation-restore')","Recently deleted and restore controls retained");
        await ClickElement("#history-trash");await ClickElement("#sidebar-scrim");
        await Check("document.body.dataset.sidebarOpen==='false' && document.activeElement.id==='sidebar-toggle'","Outside click closes with focus returned");
        await ClickElement("#connection-toggle");await Check("!document.getElementById('connection').hidden && document.getElementById('connection').contains(document.getElementById('library-connection')) && !document.querySelector('.library-footer')","Connection status lives only in connection settings");
        await ClickElement("#connection-toggle");await ClickElement("#sidebar-toggle");await ClickElement("#new");await Until("document.getElementById('input').value===''");
        await Check("document.body.dataset.sidebarOpen==='false'","New record closes drawer");
        await Check("uiErrors.length===0","No script errors or unhandled rejections");
        if(sends!=0||fills!=0)throw new Exception("Navigation must not generate or fill");
    }
}
