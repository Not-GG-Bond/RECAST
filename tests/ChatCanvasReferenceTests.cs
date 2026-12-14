using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Real chat WebView running offscreen, with isolated storage and local host replies.
// No Photoshop, Codex, network API or production profile is involved.
class ChatCanvasReferenceTests : Form {
    readonly string root,output;
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    readonly string blue=Pixel(Color.Blue),yellow=Pixel(Color.Yellow),red=Pixel(Color.Red),green=Pixel(Color.Lime);
    Dictionary<string,object> heldCapture,sent;
    bool holdCapture,failCapture;
    string draft="";
    int captures,sends,passes;
    protected override bool ShowWithoutActivation {get{return true;}}
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new ChatCanvasReferenceTests(args[0]));}
    ChatCanvasReferenceTests(string path){
        root=Path.GetFullPath(path);output=Path.Combine(root,"test-results","chat-canvas-reference");
        StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ShowInTaskbar=false;ClientSize=new Size(620,780);Controls.Add(web);
        Load+=async delegate{try{await Run();Console.WriteLine("RESULT: "+passes+" PASS / 0 FAIL");}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}finally{Close();}};
    }
    static string Pixel(Color color){using(var bitmap=new Bitmap(20,12))using(var graphics=Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){graphics.Clear(color);bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);return "data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());}}
    async Task<string> Eval(string code){return await web.CoreWebView2.ExecuteScriptAsync(code);}
    async Task Until(string code){for(int i=0;i<300;i++){if(await Eval("Boolean("+code+")")=="true")return;await Task.Delay(20);}throw new Exception("Readiness timeout: "+code+"; errors="+await Eval("JSON.stringify(uiErrors)"));}
    async Task Assert(string code,string label){Check(await Eval("Boolean("+code+")")=="true",label);}
    void Check(bool value,string label){if(!value)throw new Exception(label);passes++;Console.WriteLine("PASS: "+label);Console.Out.Flush();}
    async Task Mouse(string selector){
        var point=Json.Object(await Eval("(()=>{const r=document.querySelector("+Json.Encode(selector)+").getBoundingClientRect();return{x:r.left+r.width/2,y:r.top+r.height/2}})()"));
        double x=Convert.ToDouble(point["x"]),y=Convert.ToDouble(point["y"]);
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type="mousePressed",x=x,y=y,button="left",clickCount=1}));
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type="mouseReleased",x=x,y=y,button="left",clickCount=1}));await Task.Delay(30);
    }
    async Task Space(){
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",Json.Encode(new{type="keyDown",key=" ",code="Space",windowsVirtualKeyCode=32,nativeVirtualKeyCode=32}));
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",Json.Encode(new{type="keyUp",key=" ",code="Space",windowsVirtualKeyCode=32,nativeVirtualKeyCode=32}));await Task.Delay(30);
    }
    object State(bool busy=false,object[] messages=null){return new{connected=true,busy=busy,status="本地测试",models=new[]{new{model="fixture",displayName="Fixture",supportedReasoningEfforts=new[]{new{reasoningEffort="medium"}},defaultReasoningEffort="medium"}},model="fixture",effort="medium",skills=new object[0],draft="",messages=messages??new object[0]};}
    void Reply(Dictionary<string,object> message,object value,bool ok=true){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(message,"id"),ok=ok,value=value,error=ok?null:"无法读取当前画面"}));}
    void Message(object sender,CoreWebView2WebMessageReceivedEventArgs args){
        var message=Json.Object(args.WebMessageAsJson);string command=Json.Str(message,"command");var data=CodexRpc.GetObject(message,"data")??new Dictionary<string,object>();
        object value=true;
        if(command=="chat-init")value=State();
        if(command=="ui-init")value=new{appearance="ios",theme="dark"};
        if(command=="chat-draft")draft=Json.Str(data,"text");
        if(command=="chat-send"){sent=data;sends++;}
        if(command=="chat-capture-current"){
            captures++;if(holdCapture){heldCapture=message;return;}
            if(failCapture){Reply(message,null,false);return;}
            value=new{name="当前画面.png",dataUrl=captures==1?red:green,width=20,height=12};
        }
        Reply(message,value);
    }
    void Publish(bool busy=false,object[] messages=null){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{chat=State(busy,messages)}));}
    async Task SetDraft(string value){await Eval("input.value="+Json.Encode(value)+";input.setSelectionRange(input.value.length,input.value.length);input.dispatchEvent(new Event('input',{bubbles:true}));");}
    async Task Upload(string[] names,string[] urls,int expected,bool paste=false){
        await Until("!capture.disabled && !document.getElementById('attach').disabled");
        await Eval("(()=>{const d=new DataTransfer();const names="+Json.Encode(names)+",urls="+Json.Encode(urls)+";for(let i=0;i<names.length;i++){const bytes=Uint8Array.from(atob(urls[i].split(',')[1]),c=>c.charCodeAt(0));d.items.add(new File([bytes],names[i],{type:'image/png'}));}document.dispatchEvent("+(paste?"new ClipboardEvent('paste',{clipboardData:d,bubbles:true,cancelable:true})":"new DragEvent('drop',{dataTransfer:d,bubbles:true,cancelable:true})")+");})()");
        await Until("document.querySelectorAll('.attachment').length==="+expected+" && !capture.disabled");
    }
    static Color ImageColor(object raw){var image=(Dictionary<string,object>)raw;string data=Json.Str(image,"dataUrl");using(var stream=new MemoryStream(Convert.FromBase64String(data.Substring(data.IndexOf(',')+1))))using(var bitmap=new Bitmap(stream))return bitmap.GetPixel(0,0);}
    async Task Run(){
        Directory.CreateDirectory(output);var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(output,"webview-profile"));await web.EnsureCoreWebView2Async(environment);
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.uiErrors=[];addEventListener('error',e=>uiErrors.push(e.message));addEventListener('unhandledrejection',e=>uiErrors.push(String(e.reason)));");
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);web.CoreWebView2.WebMessageReceived+=Message;
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.enable","{}");await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.setCacheDisabled","{\"cacheDisabled\":true}");
        web.Source=new Uri("https://ps-ai-canvas.local/chat.html");await Until("document.readyState==='complete' && document.getElementById('capture-current') && !document.getElementById('model').disabled");
        await Eval("window.input=document.getElementById('input');window.capture=document.getElementById('capture-current');");
        await Assert("!document.getElementById('ui-appearance') && !capture.disabled","Chat has one small current-canvas action and no independent appearance selector");
        await Upload(new[]{"蓝图.png","黄图.png"},new[]{blue,yellow},2);
        await Assert("Array.from(document.querySelectorAll('.attachment-number')).map(x=>x.textContent).join(',')==='图1,图2'","Uploaded chat attachments visibly match their send-order numbers");
        await SetDraft("参考图1 的产品，@图2 的光影；保留图99和123");
        holdCapture=true;await Mouse("#capture-current");
        await Assert("capture.disabled && document.getElementById('attach').disabled && document.getElementById('send').disabled && document.querySelectorAll('.attachment').length===2","Capture disables conflicting operations and leaves existing attachments until it succeeds");
        await Mouse("#capture-current");await Eval("capture.onclick();capture.onclick();");Check(captures==1 && sends==0,"Repeated capture clicks and direct double activation do not start duplicate requests or send a chat message");
        await SetDraft("参考图1 的产品，@图2 的光影；保留图99和123，新增文字");
        holdCapture=false;Reply(heldCapture,new{name="当前画面.png",dataUrl=red,width=20,height=12});heldCapture=null;
        await Until("document.querySelectorAll('.attachment').length===3 && !capture.disabled");
        await Assert("Array.from(document.querySelectorAll('.attachment-name')).map(x=>x.textContent).join(',')==='当前画面.png,蓝图.png,黄图.png' && input.value==='参考图2 的产品，@图3 的光影；保留图99和123，新增文字' && input.selectionStart===input.value.length","Current canvas becomes image 1; existing images and draft references move once, preserving new typing and the caret");
        await Task.Delay(520);Check(draft=="参考图2 的产品，@图3 的光影；保留图99和123，新增文字","The renumbered draft is persisted through the normal chat draft route");
        await Mouse("#capture-current");await Until("!capture.disabled");
        await Assert("document.querySelectorAll('.attachment').length===3 && input.value.startsWith('参考图2 的产品，@图3')","Refreshing current canvas replaces image 1 without duplicate thumbnails or repeated renumbering");
        await Mouse("#send");await Until("!capture.disabled && document.querySelectorAll('.attachment').length===0");
        var images=Json.Array(sent,"images");Check(images.Length==3 && ImageColor(images[0]).G==255 && ImageColor(images[1]).B==255 && ImageColor(images[2]).R==255 && ImageColor(images[2]).G==255,"Actual chat-send payload carries refreshed current canvas first, followed by the two original reference pixels");
        Check(Json.Str((Dictionary<string,object>)images[0],"source")=="canvas" && Json.Str(sent,"text").StartsWith("参考图2"),"The sent text and explicit canvas source agree with the displayed numbered attachments");
        await Upload(new[]{"一.png","二.png","三.png","四.png","五.png"},new[]{blue,blue,blue,blue,blue},5,true);
        await SetDraft("图1 @参考图2 参考图3 图99");failCapture=true;await Mouse("#capture-current");await Until("!capture.disabled");
        await Assert("document.querySelectorAll('.attachment').length===5 && input.value==='图1 @参考图2 参考图3 图99' && !document.getElementById('notice').hidden","A failed capture preserves all five pasted images and the unmodified draft");failCapture=false;
        await Mouse(".attachment button");
        await Assert("document.querySelectorAll('.attachment').length===4 && input.value==='（图片已移除） @参考图1 参考图2 图99'","Removing an attachment renumbers remaining references without silently redirecting the removed image number");
        Publish(true);await Until("!document.getElementById('stop').hidden && !capture.disabled");await Mouse("#capture-current");await Until("document.querySelectorAll('.attachment').length===5 && !capture.disabled");Check(captures==4,"Busy chat can capture the current canvas for the next draft");await Mouse(".attachment button");Publish();await Until("!capture.disabled && document.querySelectorAll('.attachment').length===4");
        await Upload(new[]{"六.png"},new[]{yellow},5);await SetDraft("五张参考图");await Mouse("#send");await Until("!capture.disabled && document.querySelectorAll('.attachment').length===0");
        Check(Json.Array(sent,"images").Length==5 && Json.Str((Dictionary<string,object>)Json.Array(sent,"images")[4],"name")=="六.png","Five frontend attachments all reach chat-send without truncation and keep the visible order");
        var history=new object[]{new{id="preview",role="user",text="图1 和图2",previews=new[]{new{name="历史一.png",dataUrl=red},new{name="历史二.png",dataUrl=blue}},images=new[]{"历史一.png","历史二.png"}}};Publish(false,history);await Until("document.querySelectorAll('.message-image-number').length===2");
        await Assert("Array.from(document.querySelectorAll('.message-image-number')).map(x=>x.textContent).join(',')==='图1,图2' && document.querySelectorAll('.message-images img')[0].alt.startsWith('图1')","Historical sent image previews retain their original per-message numbering and order");
        await Mouse("#new");await Until("document.querySelectorAll('.attachment').length===0");await Eval("capture.focus();");await Space();await Until("!capture.disabled && document.querySelectorAll('.attachment').length===1");
        await Assert("document.querySelector('.attachment-number').textContent==='图1' && !input.value && document.getElementById('send').disabled","A trusted keyboard Space captures canvas as image 1 without automatically sending or inventing a prompt");
        ClientSize=new Size(480,720);await Task.Delay(100);
        await Assert("document.querySelector('.controls').scrollWidth<=document.querySelector('.controls').clientWidth && capture.getBoundingClientRect().right<=innerWidth","Current-canvas button and chat controls fit the supported narrow window");
        using(var stream=File.Create(Path.Combine(output,"chat-canvas.png")))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await Mouse("#new-inline");await Until("document.querySelectorAll('.attachment').length===0 && !capture.disabled");await Upload(new[]{"一.png","二.png","三.png"},new[]{blue,yellow,red},3);await SetDraft("图1、图2、图3");
        await Assert("input.isContentEditable && input.value==='图1、图2、图3' && input.querySelectorAll('.prompt-reference').length===3 && input.querySelectorAll('.prompt-reference img')[1].src===document.querySelectorAll('.attachment img')[1].src","Chat natural image labels automatically preview the exact attached images without changing the sent text");
        await Eval(@"input.focus();input.setSelectionRange(input.value.length,input.value.length);input.setRangeText('!');input.dispatchEvent(new Event('input',{bubbles:true}));window.moveChat=(from,to,after=false)=>{const cards=Array.from(document.querySelectorAll('.attachment')),source=cards[from],target=cards[to],transfer=new DataTransfer();source.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true}));source.dispatchEvent(new DragEvent('dragstart',{dataTransfer:transfer,bubbles:true,cancelable:true}));const r=target.getBoundingClientRect(),args={dataTransfer:transfer,clientX:after?r.right-1:r.left+1,clientY:r.top+10,bubbles:true,cancelable:true};target.dispatchEvent(new DragEvent('dragover',args));target.dispatchEvent(new DragEvent('drop',args));document.dispatchEvent(new DragEvent('dragend',{dataTransfer:transfer,bubbles:true}));};moveChat(2,0);");
        await Assert("input.value==='图2、图3、图1!' && Array.from(document.querySelectorAll('.attachment-name'),n=>n.textContent).join(',')==='三.png,一.png,二.png' && document.getElementById('drop').hidden","Dragging chat attachments moves pixels, labels and prompt bindings together without triggering file import");
        await Eval("input.dispatchEvent(new KeyboardEvent('keydown',{key:'z',ctrlKey:true,bubbles:true,cancelable:true}));");await Assert("input.value==='图2、图3、图1' && input.querySelectorAll('.prompt-reference').length===3","Chat undo history retains reordered image bindings");
        await Eval("input.dispatchEvent(new KeyboardEvent('keydown',{key:'y',ctrlKey:true,bubbles:true,cancelable:true}));");
        Publish(true);await Until("!document.getElementById('stop').hidden && !capture.disabled");await Eval("moveChat(0,2,true);");await Assert("input.value==='图1、图2、图3!' && document.querySelector('.attachment-name').textContent==='一.png'","Active chat reply allows next-draft reordering and preserves image bindings");await Eval("moveChat(2,0);");Publish();await Until("!capture.disabled");
        using(var stream=File.Create(Path.Combine(output,"chat-natural-references.png")))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await Mouse("#send");await Until("!capture.disabled && document.querySelectorAll('.attachment').length===0");
        var reordered=Json.Array(sent,"images");Check(Json.Str(sent,"text")=="图2、图3、图1!" && reordered.Length==3 && ImageColor(reordered[0]).R==255 && ImageColor(reordered[0]).G==0 && ImageColor(reordered[1]).B==255 && ImageColor(reordered[2]).G==255,"Actual chat-send carries clean natural labels and all image bytes in the manually reordered sequence");
        await Upload(new[]{"甲.png","乙.png","丙.png"},new[]{blue,yellow,red},3);await SetDraft("比较 @当前画面 与 @参考图1");
        holdCapture=true;var beforeSends=sends;await Mouse("#send");
        await Assert("input.disabled && document.getElementById('send').disabled","Delayed current-canvas capture locks the draft");
        await Eval("document.getElementById('send').onclick();document.getElementById('send').onclick();");Check(sends==beforeSends,"Delayed capture does not submit a duplicate message");
        holdCapture=false;Reply(heldCapture,new{name="当前画面.png",dataUrl=green,width=20,height=12});heldCapture=null;
        await Until("!capture.disabled && document.querySelectorAll('.attachment').length===0");
        Check(Json.Str(sent,"text").Contains("@参考图4") && Json.Array(sent,"images").Length==4 && Json.Str((Dictionary<string,object>)Json.Array(sent,"images")[3],"source")=="canvas","Current-image mention is mapped to its actual appended reference number while existing references keep their numbers");
        await Assert("uiErrors.length===0","Complete canvas-reference flow has no script errors or unhandled rejections");
    }
}
