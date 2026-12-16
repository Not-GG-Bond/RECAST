using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class ReferenceMentionPopupTests : Form {
    [DllImport("user32.dll")] static extern IntPtr GetFocus();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtrW(IntPtr window,int index);
    readonly string root,output;
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    ReferenceMentionPopup popup;
    int passes,expands,previews,shows,hides,snapshots;
    bool active=true;
    Dictionary<string,object> lastMenu;
    readonly List<string> errors=new List<string>();
    protected override bool ShowWithoutActivation{get{return true;}}
    [STAThread]static void Main(string[] args){
        Application.EnableVisualStyles();using(var log=new StreamWriter(args[2],false,new System.Text.UTF8Encoding(true))){Console.SetOut(log);Application.Run(new ReferenceMentionPopupTests(args[0],args[1]));}
    }
    ReferenceMentionPopupTests(string root,string output){
        this.root=root;this.output=output;Text="AI Fill private fixture";StartPosition=FormStartPosition.Manual;Location=new Point(120,480);ClientSize=new Size(620,170);ShowInTaskbar=false;Controls.Add(web);
        Load+=async delegate{try{await Run();}catch(Exception e){errors.Add(e.ToString());Console.WriteLine("FAIL: "+e);}finally{Console.WriteLine("RESULT: "+passes+" PASS / "+errors.Count+" FAIL");Console.Out.Flush();Environment.ExitCode=errors.Count==0?0:1;if(popup!=null)popup.Dispose();Close();}};
    }
    void Check(bool condition,string label){if(!condition)throw new Exception(label);passes++;Console.WriteLine("PASS: "+label);Console.Out.Flush();}
    async Task<string> Eval(string source){return await web.CoreWebView2.ExecuteScriptAsync(source);}
    async Task Until(string source){for(int i=0;i<250;i++){if(await Eval("Boolean("+source+")")=="true")return;await Task.Delay(20);}throw new Exception("Timeout: "+source+" "+await Eval("[window.popupErrors,document.getElementById('status')?.textContent,document.querySelectorAll('.reference-card').length]"));}
    async Task WaitPopup(){for(int i=0;i<100;i++){if(popup.Visible)return;await Task.Delay(20);}throw new Exception("Popup not shown; "+await Eval("JSON.stringify({focus:document.activeElement.id,text:p.value,errors:window.popupErrors})"));}
    async Task Set(string value){await Eval("p.value="+Json.Encode(value)+";p.focus();p.setSelectionRange(p.value.length,p.value.length);p.dispatchEvent(new Event('input',{bubbles:true}));");}
    async Task Key(string key,string code,int number){foreach(string kind in new[]{"keyDown","keyUp"})await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",Json.Encode(new{type=kind,key=key,code=code,windowsVirtualKeyCode=number}));await Task.Delay(40);}
    string Thumbnail(){using(var bitmap=new Bitmap(60,40)){using(var g=Graphics.FromImage(bitmap)){g.Clear(Color.SeaGreen);g.FillRectangle(Brushes.Gold,20,5,20,30);}using(var stream=new MemoryStream()){bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);return ApiClient.DataUrl(stream.ToArray());}}}
    async void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){try{
        var message=Json.Object(e.WebMessageAsJson);string command=Json.Str(message,"command");var data=message.ContainsKey("data")?message["data"] as Dictionary<string,object>:null;object result=true;
        if(command=="reference-mentions"){lastMenu=data;snapshots++;popup.UpdateMenu(data,"dark");return;}
        if(command=="init")result=new{settings=new{baseUrl="https://example.invalid/v1",imageModel="gemini-nano-banana-2.1",imageProtocol="gemini"},apiKey="fixture",models=ModelCatalog.Presets,panel=new{pinned=false},referencePopup=true,references=new[]{new{mentionId=1,name="product.png",dataUrl=Thumbnail(),bytes=100},new{mentionId=2,name="lighting.png",dataUrl=Thumbnail(),bytes=100}}};
        if(command=="ui-init")result=new{appearance="ios",theme="dark",taskbar=new{},taskbarResting=false,editorExpanded=false};
        if(command=="expand")expands++;
        if(command=="preview-current-canvas"){previews++;await Task.Delay(220);result=new{dataUrl=Thumbnail()};}
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(message,"id"),ok=true,value=result}));
    }catch(Exception error){errors.Add(error.ToString());}}
    async Task Run(){
        Directory.CreateDirectory(output);
        var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(output,"profile"));await web.EnsureCoreWebView2Async(environment);
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
        popup=new ReferenceMentionPopup(web,this,()=>active);popup.VisibleChanged+=delegate{if(popup.Visible)shows++;else hides++;};
        popup.Picked+=(session,id)=>web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{referenceMentionPick=new{session=session,mentionId=id}}));
        popup.Hovered+=(session,id)=>web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{referenceMentionHover=new{session=session,mentionId=id}}));
        popup.Dismissed+=session=>web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{referenceMentionDismiss=session}));
        web.CoreWebView2.WebMessageReceived+=Message;
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.popupErrors=[];window.addEventListener('error',e=>popupErrors.push(e.message));window.addEventListener('unhandledrejection',e=>popupErrors.push(String(e.reason)));");
        web.Source=new Uri("https://ps-ai-canvas.local/index.html");await Until("document.readyState==='complete' && document.getElementById('prompt')?.isContentEditable && document.querySelectorAll('.reference-card').length===2");
        await Eval("window.p=document.getElementById('prompt');");await Task.Delay(150);
        var original=Bounds;int oldExpands=expands;
        await Set("保留原图，参考 @");await WaitPopup();
        long initialSession=popup.Session;var focus=GetFocus();var handle=popup.Handle;int countSnapshots=snapshots;
        await Task.Delay(950);
        Check(popup.Visible && shows==1 && hides==0 && popup.Handle==handle && popup.Session==initialSession,"Typing @ and asynchronous thumbnails keep one stable native popup handle with no hide/show flicker");
        Check(expands==oldExpands && Bounds==original,"Opening and updating @ never resize, move, or re-layout the toolbar");
        Check(previews==1 && snapshots-countSnapshots<8,"Preview completion does not restart autocomplete or form a message/layout loop");
        Check(GetFocus()==focus && await Eval("document.activeElement===p")=="true","Opening and updating the popup preserves the native focus and prompt caret");
        Check((GetWindowLongPtrW(handle,-20).ToInt64()&0x08000080)==0x08000080 && SendMessage(handle,0x0021,IntPtr.Zero,IntPtr.Zero)==new IntPtr(3),"Popup has NOACTIVATE/TOOLWINDOW styles and explicitly refuses mouse activation");
        var box=(Dictionary<string,object>)lastMenu["anchor"];var view=(Dictionary<string,object>)lastMenu["viewport"];
        var trigger=web.PointToScreen(new Point((int)(Convert.ToDouble(box["x"])*web.Width/Convert.ToDouble(view["width"])),(int)(Convert.ToDouble(box["y"])*web.Height/Convert.ToDouble(view["height"]))));
        Check(Math.Abs(popup.Left-(trigger.X-10))<=2 && popup.Bottom<=trigger.Y-5 && popup.Top<Top,"Popup is aligned to the typed @ above the editor and extends outside the unchanged toolbar");
        Check(await Eval("document.getElementById('reference-mentions').hidden")=="true","Native mode suppresses the old fixed in-WebView dialog");
        await SavePreview("reference-popup-dark.png");popup.SetTheme("light");await SavePreview("reference-popup-light.png");popup.SetTheme("dark");
        await Key("ArrowDown","ArrowDown",40);await Key("Enter","Enter",13);await Until("p.value.includes('@参考图1')");
        Check(!popup.Visible && await Eval("p.querySelectorAll('.prompt-reference img').length===1 && document.activeElement===p")=="true","Keyboard choice inserts the correct thumbnail and returns to the original prompt without generating");
        await Set("@");await WaitPopup();var empty=popup.Location;await Key("Escape","Escape",27);
        await Set("现在根据更靠右的引用位置调整 @");await WaitPopup();
        Check(popup.Left>empty.X+70,"Popup follows @ horizontally instead of staying at a fixed taskbar coordinate");
        var stale=new Dictionary<string,object>(lastMenu);await Key("Escape","Escape",27);popup.UpdateMenu(stale,"dark");
        Check(!popup.Visible,"Delayed snapshots from an escaped session cannot reopen the popup");
        await Set("@参考图1 很长的一段说明文字\n第二行参考 @");await WaitPopup();
        await Task.Delay(80);var selected=await Eval("JSON.stringify([p.selectionStart,p.selectionEnd,p.innerHTML,p.scrollTop])");var anchorWithChip=Json.Encode(lastMenu["anchor"]);
        await Eval("for(let i=0;i<30;i++)document.dispatchEvent(new Event('selectionchange'))");await Task.Delay(100);
        Check(await Eval("JSON.stringify([p.selectionStart,p.selectionEnd,p.innerHTML,p.scrollTop])")==selected && Json.Encode(lastMenu["anchor"])==anchorWithChip,"Multiline and inline-chip anchor measurements preserve DOM, selection and scrolling");
        await Key("Escape","Escape",27);
        await Set("use @prod keep suffix");await Eval("p.setSelectionRange('use @prod'.length,'use @prod'.length);p.dispatchEvent(new Event('input',{bubbles:true}));");await WaitPopup();
        var mouseSnapshot=Json.Object(Json.Encode(lastMenu));SendMessage(popup.Handle,0x0201,new IntPtr(1),new IntPtr((48<<16)|90));popup.UpdateMenu(mouseSnapshot,"dark");
        Check(!popup.Visible,"A queued thumbnail update cannot flash the menu open again after a native mouse choice");await Until("p.value==='use @参考图1 keep suffix'");
        Check(!popup.Visible && await Eval("p.selectionStart==='use @参考图1'.length && document.activeElement===p")=="true","Native mouse selection preserves suffix, thumbnail and saved caret without stealing activation");
        await Set("@");await WaitPopup();active=false;await Task.Delay(200);
        Check(!popup.Visible && await Eval("p.getAttribute('aria-expanded')==='false'")=="true","Leaving the active editor dismisses native and web menu state together");active=true;
        await Set("@");await WaitPopup();Hide();await Task.Delay(50);Check(!popup.Visible,"Hiding the toolbar also hides its owned popup");Show();
        await Set("@");await WaitPopup();Left+=30;await Task.Delay(50);Check(popup.Left>=Left,"Popup follows host movement while it remains open");
        await Key("Escape","Escape",27);
        await Set("@");await WaitPopup();await Eval("p.dispatchEvent(new CompositionEvent('compositionstart'));p.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',isComposing:true,bubbles:true,cancelable:true}));");await Task.Delay(60);
        Check(!popup.Visible && await Eval("p.value==='@'")=="true","IME composition closes autocomplete and confirmation does not pick or submit an image");await Eval("p.dispatchEvent(new CompositionEvent('compositionend'));");await WaitPopup();await Key("Escape","Escape",27);
        foreach(int width in new[]{460,620,980})foreach(int height in new[]{140,170,264}){
            ClientSize=new Size(width,height);await Task.Delay(30);await Set("@");await WaitPopup();var size=ClientSize;
            Check(ClientSize==size && popup.Visible,"Caret popup works with unchanged "+width+"x"+height+" compact toolbar");await Key("Escape","Escape",27);
        }
        foreach(var work in new[]{new Rectangle(0,0,1920,1080),new Rectangle(-1920,0,1920,1080),new Rectangle(0,-1080,1920,1080),new Rectangle(0,0,320,240)})foreach(float dpi in new[]{1f,1.25f,1.5f,2f}){
            var size=new Size((int)(300*dpi),(int)(154*dpi));
            foreach(var at in new[]{new Point(work.Left+2,work.Top+2),new Point(work.Right-2,work.Bottom-2),new Point(work.Left+work.Width/2,work.Top+work.Height/2)}){
                var placed=ReferenceMentionPopup.Place(new Rectangle(at,new Size(8,20)),size,work,7);
                Check(work.Contains(placed),"Popup stays in monitor working area at "+dpi+" scale and "+at);
            }
        }
        var topCase=ReferenceMentionPopup.Place(new Rectangle(100,2,8,20),new Size(300,154),new Rectangle(0,0,1920,1080),7);Check(topCase.Top==29,"Near the monitor top, the menu falls below @ instead of clipping");
        // Web messages are asynchronous. Drain the preceding Escape before
        // taking the baseline, then observe each close instead of assuming a
        // fixed 40 ms delay means the native popup has handled it.
        await Until("p.getAttribute('aria-expanded')==='false'");
        for(int i=0;i<100 && popup.Visible;i++)await Task.Delay(20);
        Check(!popup.Visible,"Previous menu session is closed before repeated-action sampling");
        int priorPreviews=previews,priorShows=shows,priorHides=hides;var fixedBounds=Bounds;
        for(int i=0;i<24;i++){
            await Set("repeat @");await WaitPopup();await Key("Escape","Escape",27);
            await Until("p.getAttribute('aria-expanded')==='false'");
            for(int wait=0;wait<100 && popup.Visible;wait++)await Task.Delay(20);
            Check(!popup.Visible && shows-priorShows==i+1 && hides-priorHides==i+1,
                "Repeated menu action "+(i+1)+" completed exactly one open/close; shows="+(shows-priorShows)+", hides="+(hides-priorHides));
        }
        Check(shows-priorShows==24 && hides-priorHides==24 && previews-priorPreviews<=24 && Bounds==fixedBounds,"Repeated @/Escape opens and closes once per action without changing host geometry or duplicating preview requests");
        await Set("@");await WaitPopup();var many=Json.Object(Json.Encode(lastMenu));await Key("Escape","Escape",27);
        many["session"]=100000;many["open"]=true;many["active"]=0;many["items"]=Enumerable.Range(1,25).Select(i=>new{mentionId=i,label="reference "+i,name="fixture-"+i,thumbnail=i==1?"data:image/png;base64,bad":Thumbnail()}).ToArray();
        many=Json.Object(Json.Encode(many));
        popup.UpdateMenu(many,"dark");SendMessage(popup.Handle,0x020A,new IntPtr(-120<<16),IntPtr.Zero);
        popup.UpdateMenu(many,"dark");string pickedAfterWheel=null;popup.Picked+=(sid,id)=>pickedAfterWheel=id;
        SendMessage(popup.Handle,0x0201,new IntPtr(1),new IntPtr((48<<16)|90));
        Check(pickedAfterWheel=="2","Twenty-five references scroll correctly and thumbnail refresh does not reset mouse-wheel position; malformed preview is tolerated");
        many["session"]=100001;many["active"]=24;popup.UpdateMenu(many,"dark");SendMessage(popup.Handle,0x0201,new IntPtr(1),new IntPtr(((32+5*38+16)<<16)|90));
        Check(pickedAfterWheel=="25","Keyboard highlight of a later reference scrolls it into the visible rows and selects the matching original ID");
        many["session"]=100002;((Dictionary<string,object>)many["anchor"])["x"]=Double.PositiveInfinity;popup.UpdateMenu(many,"dark");Check(!popup.Visible,"Invalid or offscreen caret coordinates cannot leave a detached popup visible");
        await Eval(@"(()=>{
          const field=document.createElement('textarea');document.body.append(field);
          const refs=[1,2].map(mentionId=>({mentionId,name:'fixture',thumbnail:document.querySelector('.reference-card img').src}));
          const editor=createReferencePrompt(field,()=>refs), input=editor.input;
          input.value='请按参考图2修改，使用图1的构图，保留主图2';
          input.setSelectionRange(input.value.length,input.value.length);input.setRangeText('！');input.dispatchEvent(new Event('input'));
          editor.remapReferenceIds({1:2,2:1});
          window.swapped=input.value;window.chips=input.querySelectorAll('.prompt-reference').length;
          editor.remapReferenceIds({1:null,2:1});window.removed=input.value;
          input.dispatchEvent(new KeyboardEvent('keydown',{key:'z',ctrlKey:true,bubbles:true,cancelable:true}));
          window.undone=input.value;input.remove();return true;
        })()");
        Check(await Eval("swapped==='请按参考图1修改，使用图2的构图，保留主图2！' && chips===2")=="true","Chinese inline labels keep the correct image identity after a reorder");
        Check(await Eval("removed==='请按（参考图已移除）修改，使用图1的构图，保留主图2！' && undone===removed.slice(0,-1)")=="true","Undo cannot rebind deleted references or rewrite ordinary product text");
        // Exercise the real host preview method without constructing/attaching
        // a FillBar. No Photoshop process or COM object exists in this fixture.
        var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));
        GC.SuppressFinalize(bar);
        var preview=typeof(FillBar).GetMethod("PreviewCurrentCanvas",BindingFlags.Instance|BindingFlags.NonPublic);
        Check(await ((Task<object>)preview.Invoke(bar,null))==null,"Real host @ preview returns memory-only empty state with no Photoshop, capture or UI initialization");
        Check(await Eval("popupErrors.length===0")=="true" && errors.Count==0,"Entire native menu and editing lifecycle has no page or bridge exceptions");
    }
    async Task SavePreview(string name){using(var stream=new MemoryStream()){await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);stream.Position=0;using(var bar=Image.FromStream(stream))using(var menu=new Bitmap(popup.Width,popup.Height)){
        popup.DrawToBitmap(menu,new Rectangle(Point.Empty,menu.Size));int margin=30,totalHeight=popup.Height+Height+margin*2;using(var composed=new Bitmap(Math.Max(Width,popup.Width)+margin*2,totalHeight)){using(var g=Graphics.FromImage(composed)){g.Clear(Color.FromArgb(35,35,35));g.DrawImage(bar,margin,popup.Height+margin);g.DrawImage(menu,margin+Math.Max(0,popup.Left-Left),margin);}composed.Save(Path.Combine(output,name),System.Drawing.Imaging.ImageFormat.Png);}
    }}}
}
