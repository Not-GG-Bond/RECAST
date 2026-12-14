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
class CreationInterfaceTests:Form {
    readonly string root,output,image;
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    string scene="scene1",conversation="conversation1",selected="v2",draft="",theme="dark";
    bool hasTarget=true;int passes,sends,fills;Dictionary<string,object> sent;
    object[] refs,versions;
    protected override bool ShowWithoutActivation {get{return true;}}
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new CreationInterfaceTests(args[0],args[1]));}
    CreationInterfaceTests(string path,string evidence){root=Path.GetFullPath(path);output=Path.GetFullPath(evidence);image=Sample();StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ShowInTaskbar=false;ClientSize=new Size(900,720);Controls.Add(web);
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
    object State(){return new{conversationId=conversation,connected=true,busy=false,status="本地隔离预览 · 未连接真实生成渠道",model="fixture",effort="medium",models=new[]{new{model="fixture",displayName="测试模型",defaultReasoningEffort="medium",supportedReasoningEfforts=new[]{new{reasoningEffort="medium"},new{reasoningEffort="high"}}}},skills=new object[0],conversations=new[]{new{id=conversation,title="产品主图创作",current=true}},removedConversations=new object[0],draft=draft,draftImages=new object[0],messages=new[]{new{id="user",role="user",text="保留产品结构，讨论一个更简洁的棚拍方向。"},new{id="assistant",role="assistant",text="采用左侧柔光，保留金属明暗层次。结果先在这里预览，选定后再回填PS。"}},creation=Creation()};}
    void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){var m=Json.Object(e.WebMessageAsJson);var data=CodexRpc.GetObject(m,"data")??new Dictionary<string,object>();string cmd=Json.Str(m,"command");object value=true;
        if(cmd=="chat-init")value=State();if(cmd=="ui-init")value=new{appearance="ios",theme=theme};
        if(cmd=="chat-draft")draft=Json.Str(data,"text");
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
        await Check("document.querySelector('meta[name=\"ai-fill-release\"]').content==='0.3.137'","Actually loaded final-package version 0.3.137");
        await Check("document.getElementById('creation-source').naturalWidth===640 && document.querySelectorAll('#creation-context-references figure').length===2","Acquired target and retained references are visibly distinct");
        await Check("document.getElementById('creation-generate').disabled===false && document.querySelectorAll('.message').length===2","Discussion, preview versions and explicit generation share one workspace");
        await Eval("document.getElementById('creation-content').scrollTop=0");
        await Check("document.getElementById('creation-content').clientHeight>200 && document.querySelector('.message').getBoundingClientRect().height>30","Discussion has a usable scroll viewport alongside references and results");
        await Screenshot("creation-900x720-dark.png");
        await Eval("document.getElementById('creation-results').scrollIntoView({block:'end'})");await Screenshot("creation-900x720-results-dark.png");
        ClientSize=new Size(480,480);await ClickElement("#sidebar-close");await Check("document.body.dataset.sidebarOpen!=='true'","Narrow view can dismiss history drawer and expose creative workspace");await Eval("document.documentElement.dataset.theme='light'");await Task.Delay(180);
        await Check("document.getElementById('input').getBoundingClientRect().height>=40 && document.getElementById('input').getBoundingClientRect().bottom<innerHeight && document.getElementById('send').getBoundingClientRect().bottom<=innerHeight && document.querySelector('.controls').scrollWidth<=document.querySelector('.controls').clientWidth","480x480 input and sending controls remain usable, without horizontal overflow");
        await Eval("document.getElementById('creation-content').scrollTop=0");await Screenshot("creation-480x480-light.png");
        await Eval("document.getElementById('creation-results').scrollIntoView({block:'end'})");await Screenshot("creation-480x480-results-light.png");
        await ClickElement("#creation-results .creation-version button");await Check("document.querySelector('.creation-version[data-selected=true]').querySelector('button').textContent.includes('版本 1')","Version selection changes actual current preview");
        await ClickElement("#creation-results .creation-version button:nth-of-type(2)");if(fills!=1||sends!=0)throw new Exception("Fill must not submit generation");Console.WriteLine("PASS: Fill uses fill endpoint, not generation");passes++;
        await Eval("(()=>{const d=new DataTransfer();const bytes=Uint8Array.from(atob(fixtureImage.split(',')[1]),c=>c.charCodeAt(0));d.items.add(new File([bytes],'新参考.png',{type:'image/png'}));document.dispatchEvent(new DragEvent('drop',{dataTransfer:d,bubbles:true,cancelable:true}));})()");
        await Until("document.querySelectorAll('.attachment').length===1");await Check("document.querySelector('.attachment-number').textContent==='图3'","New external reference reserves retained image numbers 1 and 2");
        await Eval("document.getElementById('input').value='结合参考图1与参考图3讨论';document.getElementById('input').dispatchEvent(new Event('input',{bubbles:true}))");await ClickElement("#send");
        if(sends!=1 || Json.Array(sent,"images").Length!=3 || !Json.Array(sent,"images").OfType<Dictionary<string,object>>().Select(r=>Convert.ToInt32(r["mentionId"])).SequenceEqual(new[]{1,2,3}))throw new Exception("Reference payload ids mismatch");passes++;Console.WriteLine("PASS: Send payload retains exact external reference numbers");
        await Eval("document.getElementById('input').value='上一张局部修改';document.getElementById('input').dispatchEvent(new Event('input',{bubbles:true}))");await ClickElement("#creation-next");await Check("!document.getElementById('input').value && document.getElementById('creation-results').hidden && document.getElementById('creation-generate').disabled && document.getElementById('creation-context-references').hidden","Next clears local draft/results/references and requires fresh PS target");
        conversation="conversation2";draft="另一个对话的已保存草稿";scene="other-scene";web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{chat=State()}));await Until("document.getElementById('input').value==='另一个对话的已保存草稿'");passes++;Console.WriteLine("PASS: Switching conversations preserves restored draft");
        await Check("uiErrors.length===0","Production-page workflow has no JS errors or unhandled rejections");
    }
}
