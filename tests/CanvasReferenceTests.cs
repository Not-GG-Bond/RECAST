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

class CanvasReferenceTests : Form {
    readonly string root;
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    int passes,failures,captures,generations,previews;
    string mode="ok";
    string draftFolder;
    protected override bool ShowWithoutActivation{get{return true;}}
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new CanvasReferenceTests(args[0]));}
    CanvasReferenceTests(string path){
        root=Path.GetFullPath(path);StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ShowInTaskbar=false;ClientSize=new Size(820,264);Controls.Add(web);
        Load+=async delegate{try{await Run();}catch(Exception e){failures++;Console.WriteLine("FAIL: "+e);}finally{Console.WriteLine("RESULT: "+passes+" PASS / "+failures+" FAIL");if(failures>0)Environment.ExitCode=1;Close();}};
    }
    async Task<string> Eval(string code){return await web.CoreWebView2.ExecuteScriptAsync(code);}
    async Task Await(string code){await Eval("window.asyncDone=false;window.asyncError='';(async()=>{"+code+";window.asyncDone=true})().catch(error=>{window.asyncError=error.message;window.asyncDone=true});");await Until("asyncDone");string error=await Eval("asyncError");if(error!="\"\"")throw new Exception(error);}
    async Task Until(string code){for(int i=0;i<300;i++){if(await Eval("Boolean("+code+")")=="true")return;await Task.Delay(20);}throw new Exception("Timeout: "+code+"; state="+await Eval("JSON.stringify({prompt:document.getElementById('prompt')?.value,status:document.getElementById('status')?.textContent})"));}
    async Task NativeDrag(int from,int to,bool after) {
        var points=Json.Object(await Eval("(()=>{const cards=document.querySelectorAll('.reference-card'),a=cards["+from+"].getBoundingClientRect(),b=cards["+to+"].getBoundingClientRect();const x=a.left+a.width*.3,y=a.top+a.height*.6;if(document.elementFromPoint(x,y)?.closest('button'))throw new Error('Drag origin overlaps a thumbnail action');return{x,y,tx:"+(after?"b.right-1":"b.left+1")+",ty:b.top+b.height/2}})()"));
        var intercepted=new TaskCompletionSource<string>();var receiver=web.CoreWebView2.GetDevToolsProtocolEventReceiver("Input.dragIntercepted");
        EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> handler=(s,e)=>intercepted.TrySetResult(e.ParameterObjectAsJson);receiver.DevToolsProtocolEventReceived+=handler;
        double x=Convert.ToDouble(points["x"]),y=Convert.ToDouble(points["y"]),tx=Convert.ToDouble(points["tx"]),ty=Convert.ToDouble(points["ty"]);
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.setInterceptDrags","{\"enabled\":true}");
        Exception failure=null;
        try {
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type="mouseMoved",x=x,y=y}));
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type="mousePressed",x=x,y=y,button="left",buttons=1,clickCount=1}));
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type="mouseMoved",x=x+12,y=y,button="left",buttons=1}));
            if(await Task.WhenAny(intercepted.Task,Task.Delay(3000))!=intercepted.Task)throw new Exception("Native thumbnail drag did not start");
            var data=Json.Object(await intercepted.Task)["data"];
            foreach(string kind in new[]{"dragEnter","dragOver","drop"})await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchDragEvent",Json.Encode(new{type=kind,x=tx,y=ty,data=data}));
        }catch(Exception ex){failure=ex;}
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type="mouseReleased",x=tx,y=ty,button="left",clickCount=1}));
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.setInterceptDrags","{\"enabled\":false}");receiver.DevToolsProtocolEventReceived-=handler;
        if(failure!=null)throw failure;
    }
    async Task Check(string code,string label){if(await Eval("Boolean("+code+")")=="true"){passes++;Console.WriteLine("PASS: "+label);}else{failures++;Console.WriteLine("FAIL: "+label+"; "+await Eval("JSON.stringify({prompt:p.value,ids:ids(),status:document.getElementById('status').textContent})"));}}
    string Snapshot(){using(var image=new Bitmap(96,64)){using(var g=Graphics.FromImage(image))g.Clear(captures%2==0?Color.CornflowerBlue:Color.DarkOrange);using(var stream=new MemoryStream()){image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);return "data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());}}}
    async void Message(object sender,CoreWebView2WebMessageReceivedEventArgs args){
        var message=Json.Object(args.WebMessageAsJson);string command=Json.Str(message,"command");object value=true;
        try{
            if(command=="init"){
                if(mode=="legacy-draft-first")await Task.Delay(100);
                value=new{settings=new{baseUrl="https://example.com/v1",imageModel="image-test",imageProtocol="openai"},models=ModelCatalog.Presets,references=mode.StartsWith("legacy-")?Enumerable.Range(2,3).Select(id=>(object)new{name="Legacy "+id,dataUrl=Snapshot(),role="auto",note="",mentionId=id,source="upload",bytes=100,width=96,height=64}).ToArray():new object[0]};
            }
            if(command=="ui-init"){
                if(mode=="legacy-images-first")await Task.Delay(100);
                value=new{appearance="ios",theme="dark",taskbar=mode.StartsWith("legacy-")?new{prompt="使用 @参考图2，光线参考图4，旧引用 @参考图1",count="1",mode="auto"}:null};
            }
            if(command=="test-mode"){mode=Json.Str((Dictionary<string,object>)message["data"],"mode");value=new{captures=captures,generations=generations,previews=previews,references=ReferenceDraft.Load(draftFolder)};}
            if(command=="preview-image")web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{previewOpened=message["data"]}));
            if(command=="preview-current-canvas"){
                previews++;bool fail=mode=="preview-failed";await Task.Delay(250);
                if(fail)throw new Exception("Canvas preview unavailable");
                value=new{name="Current canvas.png",dataUrl=Snapshot(),width=96,height=64,source="current"};
            }
            if(command=="reference-draft")ReferenceDraft.Save(draftFolder,(Dictionary<string,object>)message["data"]);
            if(command=="capture-current-reference"){
                captures++;await Task.Delay(80);
                if(mode=="failed")throw new Exception("Photoshop document is unavailable");
                value=new{name="Current canvas.png",dataUrl=mode=="invalid"?"data:image/png;base64,aW52YWxpZA==":Snapshot(),width=96,height=64,source="current"};
            }
            if(command=="generate"){
                var data=(Dictionary<string,object>)message["data"];var references=ReferenceInput.Read(data);
                if((references.Length>0 && references.Count(r=>r.Source=="canvas")!=1) || references.Where((r,index)=>r.MentionId!=index+1).Any())throw new Exception("Canvas identity or contiguous-reference host contract failed");
                generations++;web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{canvasGenerated=data}));
            }
            web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(message,"id"),ok=true,value=value}));
        }catch(Exception e){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(message,"id"),ok=false,error=e.Message}));}
    }
    async Task Run(){
        var folder=Path.Combine(root,"test-results","canvas-reference");Directory.CreateDirectory(folder);draftFolder=Path.Combine(folder,"draft-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(draftFolder);
        var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"profile-"+Guid.NewGuid().ToString("N")));await web.EnsureCoreWebView2Async(environment);
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);web.CoreWebView2.WebMessageReceived+=Message;
        web.Source=new Uri("https://ps-ai-canvas.local/index.html");await Until("document.readyState==='complete' && document.getElementById('prompt')?.isContentEditable");await Task.Delay(100);
        await Eval(@"window.p=document.getElementById('prompt');window.canvasButton=document.getElementById('reference-canvas');window.ids=()=>Array.from(document.querySelectorAll('.reference-number'),n=>n.textContent).join(',');
window.ctrl=mode=>new Promise(resolve=>{const id='canvas-test-'+Date.now();const done=e=>{if(e.data.id===id){chrome.webview.removeEventListener('message',done);resolve(e.data.value)}};chrome.webview.addEventListener('message',done);chrome.webview.postMessage({id,command:'test-mode',data:{mode}})});
window.key=(key,extra={})=>p.dispatchEvent(new KeyboardEvent('keydown',{key,bubbles:true,cancelable:true,...extra}));
window.add=async(count)=>{const dt=new DataTransfer();for(let i=0;i<count;i++){const c=document.createElement('canvas');c.width=32;c.height=24;const context=c.getContext('2d');context.fillStyle=['#a12','#3a7','#346','#cb7'][i%4];context.fillRect(0,0,32,24);const blob=await new Promise(resolve=>c.toBlob(resolve));dt.items.add(new File([blob],'ref'+i+'.png',{type:'image/png'}));}document.dispatchEvent(new DragEvent('drop',{dataTransfer:dt,bubbles:true,cancelable:true}));};
chrome.webview.addEventListener('message',e=>{if(e.data.canvasGenerated)window.generated=e.data.canvasGenerated;if(e.data.previewOpened)window.previewOpened=e.data.previewOpened});
window.add(4);");
        await Until("ids()==='1,2,3,4' && !canvasButton.disabled");
        ClientSize=new Size(1472,170);
        await Eval("p.value='@';p.focus();p.setSelectionRange(1,1);p.dispatchEvent(new Event('input',{bubbles:true}));key('ArrowDown');");
        await Until("document.querySelector('#reference-option-current img')?.naturalWidth>0");
        await Check("(()=>{const r=document.getElementById('reference-mentions').getBoundingClientRect();return r.width<=321 && r.height<=90 && r.top>=0 && r.bottom<=innerHeight && document.querySelector('#reference-option-1').getAttribute('aria-selected')==='true';})()","Wide taskbar uses a compact scrolling image picker; asynchronous thumbnail preserves keyboard highlight");
        await Eval("key('ArrowUp');key('Enter');window.previewChip=p.querySelector('[data-source=current]');window.previewImage=previewChip.querySelector('img').src;p.setRangeText('保持结构');p.dispatchEvent(new Event('input',{bubbles:true}));");
        await Check("p.value==='@当前画面 保持结构' && p.querySelector('[data-source=current] img').src===previewImage && p.selectionStart===p.value.length && ids()==='1,2,3,4'","Current-image chip displays the actual thumbnail without changing prompt text, caret or reference numbering");
        await Eval("key('z',{ctrlKey:true});");await Check("p.value==='@当前画面 ' && p.querySelector('[data-source=current] img')","Thumbnail does not add undo checkpoints");
        await Eval("p.value='@';p.focus();p.setSelectionRange(1,1);p.dispatchEvent(new Event('input',{bubbles:true}));key('Enter');window.earlyCaret=p.selectionStart;");
        await Until("p.querySelector('[data-source=current] img')?.naturalWidth>0");
        // The cached thumbnail remains visible during refresh. Wait for this
        // fixture's 250 ms reply before starting a distinct failing request.
        await Task.Delay(300);
        await Check("document.getElementById('reference-mentions').hidden && p.value==='@当前画面 ' && p.selectionStart===earlyCaret","Choosing before preview completion updates only the chip and never reopens the picker or moves the caret");
        await Await("await ctrl('preview-failed');p.value='@';p.focus();p.setSelectionRange(1,1);p.dispatchEvent(new Event('input',{bubbles:true}));");await Task.Delay(320);
        await Check("!document.getElementById('reference-mentions').hidden && !document.querySelector('#reference-option-current img') && document.querySelector('#reference-option-current .current-image-icon').textContent==='PS'","Failed current-canvas preview falls back honestly without displaying a stale thumbnail");
        await Eval("key('Escape');");await Await("window.previewCounts=await ctrl('ok');");
        await Check("previewCounts.captures===0 && previewCounts.generations===0 && previewCounts.previews===3 && ids()==='1,2,3,4'","Preview requests never capture an uploaded reference or invoke generation");
        ClientSize=new Size(820,264);
        await Eval("window.previewOpened=null;document.querySelector('.reference-card').dispatchEvent(new MouseEvent('dblclick',{bubbles:true,cancelable:true}));");await Until("previewOpened?.dataUrl");
        await Check("previewOpened.dataUrl===document.querySelector('.reference-card img').src && ids()==='1,2,3,4'","Double-clicking a reference opens its full stored pixels without inserting or reordering references");
        await Eval("p.value='参考 @参考图1';p.focus();p.setSelectionRange(p.value.length,p.value.length);window.previewOpened=null;p.querySelector('.prompt-reference').dispatchEvent(new MouseEvent('dblclick',{bubbles:true,cancelable:true}));");await Until("previewOpened?.dataUrl");
        await Check("previewOpened.dataUrl===document.querySelector('.reference-card img').src && p.value==='参考 @参考图1'","Inline thumbnail double-click uses the matching image and leaves the prompt untouched");
        await Eval("window.external=Array.from(document.querySelectorAll('.reference-card img'),n=>n.src);p.value='保留 @当前画面，使用 @参考图1 和 @参考图4';p.focus();p.setSelectionRange(p.value.length,p.value.length);p.setRangeText('!');p.dispatchEvent(new Event('input',{bubbles:true}));window.before=p.value;canvasButton.click();canvasButton.click();");
        await Until("!canvasButton.disabled && ids()==='1,2,3,4,5'");
        await Check("p.value===before.replace('@参考图1','@参考图2').replace('@参考图4','@参考图5') && p.querySelector('.prompt-reference[data-reference-id=\"2\"] img').src===external[0]","Canvas inserts as reference 1 and moves existing image bindings together");
        await Check("document.querySelector('.reference-card').dataset.source==='canvas' && Array.from(document.querySelectorAll('.reference-card img')).slice(1).every((n,i)=>n.src===external[i])","All four external images retain bytes and order after capture");
        await Check("p.selectionStart===p.value.length && p.selectionEnd===p.value.length && p.querySelector('[data-source=current]')","Caret and semantic current-image token survive numbering");
        await Eval("key('z',{ctrlKey:true});");await Check("p.value==='保留 @当前画面，使用 @参考图2 和 @参考图5'","Undo history is renumbered with its original reference bindings");
        await Eval("key('y',{ctrlKey:true});");await Check("p.value.endsWith('@参考图5!')","Redo uses shifted reference identities");
        await Eval("document.getElementById('generate').click();");await Until("generated && !document.getElementById('generate').disabled");
        await Check("generated.references.length===5 && generated.references[0].source==='canvas' && generated.references.slice(1).every((r,i)=>r.dataUrl===external[i])","Actual generation payload includes canvas first and every external image");
        await Await("window.counts=await ctrl('ok');");await Check("counts.captures===1 && counts.generations===1","Rapid repeated capture clicks trigger only one native capture");
        await Check("counts.references.length===5 && counts.references[0].source==='canvas' && counts.references[0].mentionId===1 && counts.references[4].mentionId===5","Native reference draft restores canvas identity and shifted labels across restarts");
        await Eval("p.setSelectionRange(0,0);p.setRangeText('@参考图1 ');p.dispatchEvent(new Event('input',{bubbles:true}));window.previousCanvas=document.querySelector('.reference-card img').src;window.previousPrompt=p.value;canvasButton.click();");await Until("!canvasButton.disabled && document.querySelector('.reference-card img').src!==previousCanvas");
        await Check("ids()==='1,2,3,4,5' && p.value===previousPrompt && p.querySelector('.prompt-reference[data-reference-id=\"1\"] img').src===document.querySelector('.reference-card img').src","Repeated capture refreshes snapshot and inline preview without duplicate references or renumbering");
        await Await("window.originalState=JSON.stringify({value:p.value,images:Array.from(document.querySelectorAll('.reference-card img'),n=>n.src)});await ctrl('failed');canvasButton.click();");await Until("!canvasButton.disabled && document.getElementById('status').textContent.includes('unavailable')");
        await Check("JSON.stringify({value:p.value,images:Array.from(document.querySelectorAll('.reference-card img'),n=>n.src)})===originalState","Native capture failure preserves reference list and prompt transactionally");
        await Await("await ctrl('invalid');canvasButton.click();");await Until("!canvasButton.disabled && document.getElementById('status').textContent.includes('无法解码')");
        await Check("JSON.stringify({value:p.value,images:Array.from(document.querySelectorAll('.reference-card img'),n=>n.src)})===originalState","Invalid captured bytes cannot replace or renumber existing images");
        await Await("await ctrl('ok');document.querySelector('.reference-remove').click();");
        await Check("ids()==='1,2,3,4' && Array.from(document.querySelectorAll('.reference-card img')).every((image,index)=>image.src===external[index]) && p.value.startsWith('（参考图已移除） ') && p.value.includes('@参考图1') && p.value.includes('@参考图4')","Removing current canvas restarts external references at 1 and preserves image bindings");
        await Eval("canvasButton.click();");await Until("!canvasButton.disabled && ids()==='1,2,3,4,5'");
        await Check("p.value.startsWith('（参考图已移除） ') && !p.querySelector('.prompt-reference[data-reference-id=\"1\"]')","Readding current canvas keeps removed-image text detached from the new image 1");
        await Await("document.getElementById('generate').click();window.afterStale=await ctrl('ok');");
        await Check("afterStale.generations===1 && document.getElementById('status').textContent.includes('已移除的参考图')","Removed canvas reference blocks generation before any API work");
        await Eval("key('z',{ctrlKey:true});");await Check("!p.querySelector('.prompt-reference[data-reference-id=\"1\"]') && p.value.includes('@参考图2')","Undo after canvas removal and recapture keeps external image identities");
        await Await("document.querySelectorAll('.reference-remove')[2].click();await add(1);");await Until("!document.getElementById('reference-files').disabled && document.querySelectorAll('.reference-card').length===5");
        await Check("ids()==='1,2,3,4,5' && document.querySelector('.reference-card').dataset.source==='canvas'","Ordinary add/remove preserves contiguous ordinals and current canvas at 1");
        await Check("document.getElementById('references-panel').scrollWidth<=820 && canvasButton.getBoundingClientRect().width>0","Canvas button and five references fit the taskbar without overflow");
        await Eval(@"window.fixtureRefs=[{mentionId:9,name:'Nine',dataUrl:external[0]},{mentionId:10,name:'Ten',dataUrl:external[1]}];const textarea=document.createElement('textarea');document.body.append(textarea);window.editor=createReferencePrompt(textarea,()=>fixtureRefs);window.fp=editor.input;fp.value='A@参考图9 B@参考图10 C@参考图0';fp.focus();fp.setSelectionRange(fp.value.length,fp.value.length);fp.setRangeText('!');fp.setSelectionRange(6,6);editor.shiftReferenceIds(1,()=>{fixtureRefs=fixtureRefs.map(r=>({...r,mentionId:r.mentionId+1}))});");
        await Check("fp.value==='A@参考图10 B@参考图11 C@参考图0!' && fp.selectionStart===7 && fp.selectionEnd===7","Crossing a numeric digit boundary preserves text, caret, and invalid zero labels");
        await Check("fp.querySelector('[data-reference-id=\"10\"] img').src===external[0] && fp.querySelector('[data-reference-id=\"11\"] img').src===external[1] && !fp.querySelector('[data-reference-id=\"0\"]')","Renumbering 9 to 10 updates each image once without cascading mappings");
        await Eval("fp.dispatchEvent(new KeyboardEvent('keydown',{key:'z',ctrlKey:true,bubbles:true,cancelable:true}));");
        await Check("fp.value==='A@参考图10 B@参考图11 C@参考图0' && fp.querySelectorAll('.prompt-reference').length===2","Digit-boundary history retains the correct image bindings");
        await Eval("fp.value='@参考图1000000000';window.overflowRejected=false;window.callbackRan=false;try{editor.shiftReferenceIds(1,()=>{callbackRan=true})}catch(error){overflowRejected=true}");
        await Check("overflowRejected && !callbackRan && fp.value==='@参考图1000000000'","Number overflow rejects before either text or reference mutation");
        await Eval("fp.value='@参考图10';fp.dispatchEvent(new CompositionEvent('compositionstart'));window.imeRejected=false;try{editor.shiftReferenceIds(1,()=>{callbackRan=true})}catch(error){imeRejected=true}fp.dispatchEvent(new CompositionEvent('compositionend'));");
        await Check("imeRejected && !callbackRan && fp.value==='@参考图10'","Active IME composition blocks renumbering without partially changing references");
        await Eval("fp.value='图1 / 参考图2 / @图9 / ＠参考图10 / ＠图2 / 图0 / @参考图0';fp.focus();fp.setSelectionRange(fp.value.length,fp.value.length);fp.setRangeText('!');window.naturalBefore=fp.value;editor.shiftReferenceIds(1);");
        await Check("fp.value==='图2 / 参考图3 / @图10 / ＠参考图11 / ＠图3 / 图0 / @参考图0!' && fp.selectionStart===fp.value.length","Natural and fullwidth image labels shift in one pass while preserving prefixes, zero labels and caret");
        await Eval("fp.dispatchEvent(new KeyboardEvent('keydown',{key:'z',ctrlKey:true,bubbles:true,cancelable:true}));");
        await Check("fp.value==='图2 / 参考图3 / @图10 / ＠参考图11 / ＠图3 / 图0 / @参考图0' && editor.referenceIds().includes(11)","Undo checkpoints reserve and restore all natural image-label forms with shifted identities");
        await Eval("localStorage.clear();");web.Source=new Uri("https://ps-ai-canvas.local/index.html?stale-undo-check=1");
        await Until("location.search.includes('stale-undo-check') && document.readyState==='complete' && document.getElementById('prompt')?.isContentEditable");await Task.Delay(100);
        await Eval(@"window.p=document.getElementById('prompt');window.ids=()=>Array.from(document.querySelectorAll('.reference-number'),n=>n.textContent).join(',');p.value='@参考图1 图9';p.focus();p.setSelectionRange(0,p.value.length);p.setRangeText('');p.dispatchEvent(new Event('input',{bubbles:true}));window.uploaded=false;(async()=>{const c=document.createElement('canvas');c.width=20;c.height=20;c.getContext('2d').fillRect(0,0,20,20);const blob=await new Promise(resolve=>c.toBlob(resolve));const dt=new DataTransfer();dt.items.add(new File([blob],'new.png',{type:'image/png'}));document.dispatchEvent(new DragEvent('drop',{dataTransfer:dt,bubbles:true,cancelable:true}));window.uploaded=true})();");
        await Until("uploaded && !document.getElementById('reference-files').disabled && document.querySelector('.reference-card')");
        await Check("ids()==='1' && p.value===''","First upload starts at 1 even with old image numbers in undo history");
        await Eval("p.dispatchEvent(new KeyboardEvent('keydown',{key:'z',ctrlKey:true,bubbles:true,cancelable:true}));");
        await Check("p.value==='（参考图已移除） 图9' && !p.querySelector('.prompt-reference')","Restoring a stale deleted mention cannot bind it to a later upload");
        await Eval("window.firstImage=document.querySelector('.reference-card img').src;p.value='使用图1 @参考图1';p.dispatchEvent(new Event('input',{bubbles:true}));document.querySelector('.reference-remove').click();window.add=async()=>{const c=document.createElement('canvas');c.width=8;c.height=8;const d=new DataTransfer();d.items.add(new File([await new Promise(r=>c.toBlob(r))],'new.png',{type:'image/png'}));document.dispatchEvent(new DragEvent('drop',{dataTransfer:d,bubbles:true,cancelable:true}));};add();");
        await Until("!document.getElementById('reference-files').disabled && document.querySelector('.reference-card')");
        await Check("ids()==='1' && p.value==='使用（参考图已移除） （参考图已移除）' && document.querySelector('.reference-card img').src!==firstImage","Deleting all references and adding again restarts at 1 without rebinding removed images");
        foreach(string restoreMode in new[]{"legacy-images-first","legacy-draft-first"}){
            mode=restoreMode;await Eval("localStorage.clear();");web.Source=new Uri("https://ps-ai-canvas.local/index.html?"+restoreMode);
            await Until("location.search.includes('"+restoreMode+"') && document.readyState==='complete' && document.querySelectorAll('.reference-card').length===3 && !document.getElementById('reference-files').disabled");
            await Eval("window.p=document.getElementById('prompt');window.ids=()=>Array.from(document.querySelectorAll('.reference-number'),n=>n.textContent).join(',');");
            await Check("ids()==='1,2,3' && p.value==='使用 @参考图1，光线参考图3，旧引用 （参考图已移除）' && document.querySelector('.reference-card').title.includes('Legacy 2')","Legacy 2/3/4 references restore as 1/2/3 with correct text even when "+restoreMode);
            var saved=ReferenceDraft.Load(draftFolder);CheckSaved(saved);
        }
        await Eval("while(document.querySelector('.reference-remove'))document.querySelector('.reference-remove').click();p.value='使用 图1 @参考图1';p.dispatchEvent(new Event('input',{bubbles:true}));(async()=>{const c=document.createElement('canvas');c.width=12;c.height=12;const d=new DataTransfer();d.items.add(new File([await new Promise(r=>c.toBlob(r))],'future.png',{type:'image/png'}));document.dispatchEvent(new DragEvent('drop',{dataTransfer:d,bubbles:true,cancelable:true}));})();");
        await Until("!document.getElementById('reference-files').disabled && document.querySelector('.reference-card')");
        await Check("ids()==='1' && p.value==='使用 图1 @参考图1' && p.querySelector('.prompt-reference img').src===document.querySelector('.reference-card img').src","Typing an intended image 1 before its first upload preserves the prompt and starts at 1");
        await Eval("p.focus();p.setSelectionRange(p.value.length,p.value.length);p.setRangeText('more');p.dispatchEvent(new Event('input',{bubbles:true}));document.getElementById('count').value='3';document.getElementById('mode').value='fill';document.getElementById('draft-clear').click();");
        await Until("!document.getElementById('draft-clear').disabled && p.value==='' && !document.querySelector('.reference-card')");
        await Check("document.getElementById('count').value==='3' && document.getElementById('mode').value==='fill' && !p.querySelector('.prompt-reference') && JSON.parse(localStorage.getItem('ai-fill-taskbar-draft')).prompt.length===0","One-click clear empties prompt, previews and local draft while preserving count and mode");
        await Eval("p.focus();p.dispatchEvent(new KeyboardEvent('keydown',{key:'z',ctrlKey:true,bubbles:true,cancelable:true}));");
        await Check("p.value==='' && !p.querySelector('.prompt-reference')","Undo after clear cannot revive stale reference chips or old prompts");
        CheckEmptySaved();
        await Eval(@"window.canvasButton=document.getElementById('reference-canvas');window.key=(key,extra={})=>p.dispatchEvent(new KeyboardEvent('keydown',{key,bubbles:true,cancelable:true,...extra}));window.ctrl=mode=>new Promise(resolve=>{const id='reorder-test-'+Date.now();const done=e=>{if(e.data.id===id){chrome.webview.removeEventListener('message',done);resolve(e.data.value)}};chrome.webview.addEventListener('message',done);chrome.webview.postMessage({id,command:'test-mode',data:{mode}})});chrome.webview.addEventListener('message',e=>{if(e.data.canvasGenerated)window.generated=e.data.canvasGenerated});");
        await Await("const dt=new DataTransfer();for(let i=0;i<3;i++){const c=document.createElement('canvas');c.width=24;c.height=16;const g=c.getContext('2d');g.fillStyle=['red','green','blue'][i];g.fillRect(0,0,24,16);dt.items.add(new File([await new Promise(r=>c.toBlob(r))],'sort'+i+'.png',{type:'image/png'}));}document.dispatchEvent(new DragEvent('drop',{dataTransfer:dt,bubbles:true,cancelable:true}));");await Until("ids()==='1,2,3' && !canvasButton.disabled");
        await Eval(@"window.moveRef=(from,to,after=true,drop=true)=>{const cards=Array.from(document.querySelectorAll('.reference-card')),source=cards[from],target=cards[to],transfer=new DataTransfer();source.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true}));source.dispatchEvent(new DragEvent('dragstart',{dataTransfer:transfer,bubbles:true,cancelable:true}));const r=target.getBoundingClientRect(),args={dataTransfer:transfer,clientX:after?r.right-1:r.left+1,clientY:r.top+10,bubbles:true,cancelable:true};target.dispatchEvent(new DragEvent('dragover',args));if(drop)target.dispatchEvent(new DragEvent('drop',args));else document.dispatchEvent(new DragEvent('drop',{dataTransfer:transfer,bubbles:true,cancelable:true}));document.dispatchEvent(new DragEvent('dragend',{dataTransfer:transfer,bubbles:true}));};window.reorderOriginal=Array.from(document.querySelectorAll('.reference-card img'),n=>n.src);p.value='图1，图2，图3';p.focus();p.setSelectionRange(p.value.length,p.value.length);p.setRangeText('!');p.dispatchEvent(new Event('input',{bubbles:true}));moveRef(0,2);");
        await Check("ids()==='1,2,3' && p.value==='图3，图1，图2!' && Array.from(document.querySelectorAll('.reference-card img')).every((n,i)=>n.src===reorderOriginal[[1,2,0][i]]) && Array.from(p.querySelectorAll('.prompt-reference img')).every((n,i)=>n.src===reorderOriginal[i])","Dragging first reference to the end reorders actual pixels and renumbers natural chips while preserving each mentioned image");
        await Eval("key('z',{ctrlKey:true});");await Check("p.value==='图3，图1，图2' && p.querySelectorAll('.prompt-reference').length===3","Undo after dragging preserves image identities instead of restoring obsolete ordinals");
        await Eval("key('y',{ctrlKey:true});moveRef(2,0,false);");await Check("p.value==='图1，图2，图3!' && Array.from(document.querySelectorAll('.reference-card img')).every((n,i)=>n.src===reorderOriginal[i])","Dragging backward restores the image order without cascading number replacements");
        await Await("window.reorderedSaved=await ctrl('ok');");await Check("reorderedSaved.references.every((r,i)=>r.dataUrl===reorderOriginal[i] && r.mentionId===i+1)","Native draft checkpoint saves the reordered pixels and contiguous numbers");
        await NativeDrag(0,2,true);await Check("p.value==='图3，图1，图2!' && document.querySelectorAll('.reference-card img')[2].src===reorderOriginal[0]","Trusted browser pointer drag starts from the thumbnail and completes the native drop/reorder flow offscreen");
        await Eval("moveRef(2,0,false);");
        await Eval("window.cancelledText=p.value;moveRef(0,2,true,false);");await Check("p.value===cancelledText && !document.querySelector('.reference-dragging,.reorder-before,.reorder-after') && document.getElementById('reference-drop').hidden","Dropping an internal drag outside the reference list cancels cleanly and never opens the external-file import overlay");
        await Eval("canvasButton.click();");await Until("ids()==='1,2,3,4' && !canvasButton.disabled");
        await Eval("window.draggedCanvas=document.querySelector('.reference-card img').src;p.value='图1 的构图，图2 的主体，图4 的光影';p.dispatchEvent(new Event('input',{bubbles:true}));moveRef(0,3);document.getElementById('generate').click();");await Until("generated.references.length===4 && !document.getElementById('generate').disabled");
        await Check("p.value==='图4 的构图，图1 的主体，图3 的光影' && generated.references[3].source==='canvas' && generated.references[3].mentionId===4 && generated.references[3].dataUrl===draggedCanvas && generated.prompt===p.value","Current-canvas snapshot can also be dragged; real generation payload follows the displayed image order and prompt mapping");
        await Await("window.persistedReorder=await ctrl('ok');");await Check("persistedReorder.references[3].source==='canvas' && persistedReorder.references[3].mentionId===4","Native reference draft preserves a manually reordered canvas snapshot");
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{busy=true,status="fixture busy",stage="generate"}));await Task.Delay(30);await Eval("window.busyText=p.value;moveRef(0,3);");await Check("p.value===busyText && document.querySelectorAll('.reference-card')[3].dataset.source==='canvas'","Busy generation blocks drag reordering and keeps its request snapshot stable");
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{busy=false,status="fixture ready",stage="complete"}));await Task.Delay(30);
        await Eval("document.querySelector('.reference-card').focus();");await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyDown\",\"key\":\"ArrowRight\",\"code\":\"ArrowRight\",\"windowsVirtualKeyCode\":39,\"modifiers\":1}");await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyUp\",\"key\":\"ArrowRight\",\"code\":\"ArrowRight\",\"windowsVirtualKeyCode\":39,\"modifiers\":1}");
        await Check("document.querySelectorAll('.reference-card img')[1].src===reorderOriginal[0] && document.activeElement===document.querySelectorAll('.reference-card')[1]","Trusted Alt plus arrow reorders the focused reference and keeps keyboard focus on the moved image");
        var chatReferences=Enumerable.Range(1,8).Select(i=>{
            using(var bitmap=new Bitmap(96,64))using(var graphics=Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){
                graphics.Clear(Color.FromArgb(255,i*28,255-i*25,i*18));bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                return (object)new{name="chat-"+i+".png",dataUrl="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray()),role="auto",source=i==1?"canvas":"upload",mentionId=i,width=96,height=64,bytes=stream.Length};
            }
        }).ToArray();
        await Eval("window.beforeChatGenerations=generated;window.chatExpected="+Json.Encode(chatReferences)+";");
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{promptFromChat="使用图1的主体，图4的光线和图8的构图",referencesFromChat=chatReferences,generateFromChat="chat-originals-0362"}));
        await Until("generated.chatRequestId==='chat-originals-0362' && !document.getElementById('generate').disabled");
        await Check("ids()==='1,2,3,4,5,6,7,8' && p.value==='使用图1的主体，图4的光线和图8的构图' && generated.references.every((r,i)=>r.dataUrl===chatExpected[i].dataUrl && r.mentionId===i+1) && generated.references[0].source==='canvas'","Real Direct Generate receives all eight original chat references with stable image numbers and canvas identity");
        await Check("Array.from(p.querySelectorAll('.prompt-reference')).map(n=>n.dataset.referenceId).join(',')==='1,4,8' && Array.from(p.querySelectorAll('.prompt-reference')).every(n=>n.querySelector('img').src===chatExpected[Number(n.dataset.referenceId)-1].dataUrl)","Chat image labels immediately render the corresponding inline thumbnails without remapping old taskbar references");
        await Await("window.chatSaved=await ctrl('ok');window.chatBefore=JSON.stringify({text:p.value,images:Array.from(document.querySelectorAll('.reference-card img'),n=>n.src)});window.chatGeneration=generated;");
        await Check("chatSaved.references.length===8 && chatSaved.references.every((r,i)=>r.dataUrl===chatExpected[i].dataUrl && r.mentionId===i+1)","Native draft checkpoint preserves the complete transferred chat reference group");
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{promptFromChat="must not replace valid draft",referencesFromChat=new[]{new{name="invalid.png",dataUrl="data:image/png;base64,aW52YWxpZA==",role="auto",source="upload",mentionId=1,bytes=7}},generateFromChat="invalid-chat-0362"}));
        await Until("document.getElementById('status').textContent.includes('图片内容为空')");
        await Check("JSON.stringify({text:p.value,images:Array.from(document.querySelectorAll('.reference-card img'),n=>n.src)})===chatBefore && generated===chatGeneration && p.isContentEditable && !document.getElementById('generate').disabled","Invalid chat image rejects generation and leaves the complete previous draft editable and unchanged");
        var subset=new[]{chatReferences[0],chatReferences[2]};
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{promptFromChat="图1的场景与图2的产品",referencesFromChat=subset,generateFromChat="chat-filtered-0365"}));
        await Until("generated.chatRequestId==='chat-filtered-0365' && !document.getElementById('generate').disabled");
        await Check("ids()==='1,2' && p.value==='图1的场景与图2的产品' && generated.references.length===2 && generated.references[0].dataUrl===chatExpected[0].dataUrl && generated.references[1].dataUrl===chatExpected[2].dataUrl && document.querySelector('.prompt-reference[data-reference-id=\"2\"] img').src===chatExpected[2].dataUrl","Filtered chat references replace old taskbar images, use contiguous numbers and display the correct original image 3 thumbnail as image 2");
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{promptFromChat="仅用当前 PS 底图自然修复",referencesFromChat=new object[0],generateFromChat="chat-no-references-0365"}));
        await Until("generated.chatRequestId==='chat-no-references-0365' && !document.getElementById('generate').disabled");
        await Check("ids()==='' && generated.references.length===0 && p.value==='仅用当前 PS 底图自然修复'","Explicit empty chat reference group clears old taskbar pictures before generation");
    }
    void CheckSaved(object[] saved){if(saved.Length!=3 || Json.Str((Dictionary<string,object>)Json.Object(Json.Encode(saved[0])),"mentionId")!="1")throw new Exception("Restored ordinals did not persist");passes++;Console.WriteLine("PASS: Corrected contiguous numbering persists to the native reference draft");}
    void CheckEmptySaved(){if(ReferenceDraft.Load(draftFolder).Length!=0)throw new Exception("Cleared reference draft was not saved");passes++;Console.WriteLine("PASS: Cleared reference draft persists empty to native storage");}
}
