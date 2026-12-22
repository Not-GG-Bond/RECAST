using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;
class WebViewReferenceTests : Form {
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill,AllowExternalDrop=true};
    readonly Timer timeout=new Timer{Interval=45000};
    readonly string root;
    Dictionary<string,object> generated;
    bool currentOnlyGenerated;
    int compositions;
    bool done;
    string appearance="ios";
    bool settingsOpen,referencesOpen,mentionsOpen;
    void ResizeHost(){ClientSize=new Size(ClientSize.Width,settingsOpen?640:appearance=="ios"?264:mentionsOpen?300:referencesOpen?174:100);}
    protected override bool ShowWithoutActivation{get{return true;}}
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new WebViewReferenceTests(args[0]));}
    WebViewReferenceTests(string path){
        root=Path.GetFullPath(path);StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ClientSize=new Size(820,300);ShowInTaskbar=false;
        Controls.Add(web);Load+=async delegate{try{
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"test-results","webview-reference-tests"));
            await web.EnsureCoreWebView2Async(env);
            web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
            web.CoreWebView2.WebMessageReceived+=Message;
            web.CoreWebView2.NavigationCompleted+=async delegate{try{await web.CoreWebView2.ExecuteScriptAsync(Script());}catch(Exception ex){Finish(ex.Message);}};
            web.Source=new Uri("https://ps-ai-canvas.local/index.html");timeout.Start();
        }catch(Exception ex){Finish(ex.Message);}};
        timeout.Tick+=delegate{Finish("WebView reference tests timed out");};
    }
    async void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){try{
        var msg=Json.Object(e.WebMessageAsJson);string command=Json.Str(msg,"command");
        if(command=="test-size"){ClientSize=new Size(Convert.ToInt32(msg["width"]),Convert.ToInt32(msg.ContainsKey("height")?msg["height"]:appearance=="ios"?264:300));return;}
        if(command=="test-appearance"){appearance=Json.Str(msg,"appearance");ResizeHost();web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{uiAppearance=appearance}));return;}
        if(command=="test-mention-preview"){using(var file=File.Create(Path.Combine(root,"test-results","reference-mentions.png")))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);web.CoreWebView2.PostWebMessageAsJson("{\"mentionPreviewSaved\":true}");return;}
        if(command=="test-status"){bool busy=Json.Bool(msg,"busy");web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{status="isolated reference drop test",busy=busy,stage=busy?"generate":"complete",pending=busy?1:0,batchCurrent=2,batchTotal=4,batchLoaded=1,elapsedSeconds=90,resolutionInfo="4096 x 2730 / 3000 x 2000"}));return;}
        if(command=="test-complete"){
            if(!currentOnlyGenerated)throw new Exception("Current image without uploaded references was not submitted");
            if(compositions!=2)throw new Exception("Hidden WebView composition cases did not complete");
            if(generated==null || Json.Str(generated,"count")!="4")throw new Exception("Actual browser did not submit count 4");
            var refs=ReferenceInput.Read(generated);
            if(refs.Length!=2 || refs.Any(r=>r.Role!="auto" || r.Note!=""))throw new Exception("Automatic reference purpose did not reach the host");
            if(Json.Str(generated,"prompt")!="test prompt @当前画面 @参考图1 @参考图2" || refs[0].MentionId!=1 || refs[1].MentionId!=2)throw new Exception("Mention bindings did not reach the actual host request");
            foreach(var r in refs)using(var stream=new MemoryStream(Convert.FromBase64String(r.DataUrl.Split(',')[1])))using(var image=Image.FromStream(stream))if(image.Width<1)throw new Exception("Reference bytes invalid");
            Console.WriteLine("PASS: real WebView2 FileReader/decode/sRGB preparation, compact thumbnails, add/remove, automatic purpose, 1/2/4 controls and reference payloads");
            Console.WriteLine("PASS: real WebView drag events import single/multiple files, preserve prompt, auto-open, accept five valid references, reject invalid/busy files and support empty MIME");
            Console.WriteLine("PASS: large reference downscales proportionally; taskbar and reference panel fit 820 pixels");Finish(null);return;
        }
        if(command=="test-compose"){
            Hide();var data=(Dictionary<string,object>)msg["data"];
            web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{normalizeId="composition-test",operation="compose",width=3000,height=2000,plan=new{width=3000,height=2000,paddedWidth=3000,paddedHeight=2000,left=0,top=0},images=new[]{Json.Str(data,"image")},mask=Json.Str(data,"mask")}));return;
        }
        if(command=="normalized"){
            var data=(Dictionary<string,object>)msg["data"];if(Json.Str(data,"error").Length>0)throw new Exception(Json.Str(data,"error"));
            string image=(string)Json.Array(data,"images")[0];
            using(var stream=new MemoryStream(Convert.FromBase64String(image.Split(',')[1])))using(var bitmap=new Bitmap(stream)){
                bool high=compositions==0;int w=high?4096:320,h=high?2730:240;
                if(bitmap.Width!=w || bitmap.Height!=h)throw new Exception("Native effective pixels were resized to the target instead of preserved");
                if(bitmap.GetPixel(1,1).A!=0 || bitmap.GetPixel(w*7/12,h/2).A!=255)throw new Exception("Native-size selection alpha mapping incorrect");
            }
            compositions++;Console.WriteLine("PASS: hidden WebView keeps native "+(compositions==1?"4K":"low-resolution")+" pixels, inverse frame mapping and precise selection alpha");
            web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=true,value=true}));
            web.CoreWebView2.PostWebMessageAsJson("{\"testCompositionComplete\":true}");return;
        }
        if(command=="test-error"){Finish(Json.Str(msg,"error"));return;}
        object value=true;
        if(command=="ui-init")value=new{appearance=appearance};
        if(command=="ui-appearance"){appearance=Json.Str((Dictionary<string,object>)msg["data"],"appearance");ResizeHost();}
        if(command=="expand"){var data=(Dictionary<string,object>)msg["data"];settingsOpen=Json.Bool(data,"open");referencesOpen=Json.Bool(data,"referencesOpen");mentionsOpen=Json.Bool(data,"mentionsOpen");ResizeHost();}
        if(command=="init")value=new{settings=new{baseUrl="http://127.0.0.1:1/v1",imageModel="image-test",imageProtocol="openai"},apiKey="",models=ModelCatalog.Presets};
        if(command=="generate"){
            var data=(Dictionary<string,object>)msg["data"];
            if(Json.Array(data,"references").Length==0 && Json.Str(data,"prompt")=="保留 @当前画面 的构图")currentOnlyGenerated=true;else generated=data;
            web.CoreWebView2.PostWebMessageAsJson("{\"testGenerated\":true}");
        }
        if(command=="test-mention-pass"){Console.WriteLine("PASS: "+Json.Str(msg,"label"));return;}
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=true,value=value}));
    }catch(Exception ex){Finish(ex.Message);}}
    void Finish(string error){if(done)return;done=true;timeout.Stop();if(error!=null){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}Close();}
    string Script(){return @"
(async()=>{try{
 const check=(v,m)=>{if(!v)throw new Error(m+'; references='+document.querySelectorAll('.reference-card').length+'; status='+document.getElementById('status').textContent);};
 check(!document.getElementById('variants-panel') && !document.getElementById('variants-open'),'Removed taskbar variation preview returned');
 const wait=async(predicate)=>{for(let i=0;i<200;i++){if(predicate())return;await new Promise(r=>setTimeout(r,10));}throw new Error('Timed out waiting for reference drop');};
 const file=async(w,h,type,name)=>{const c=document.createElement('canvas');c.width=w;c.height=h;const ctx=c.getContext('2d');ctx.fillStyle='#426da1';ctx.fillRect(0,0,w,h);return new File([await new Promise(r=>c.toBlob(r,type))],name,{type});};
 await new Promise(r=>setTimeout(r,100));
 const large=await prepareReference(await file(5000,1000,'image/png','large.png'));
 check(large.width===4096 && large.height===819,'Reference aspect/long edge incorrect');
 for(const type of ['image/jpeg','image/webp']){const ref=await prepareReference(await file(96,64,type,'sample'));check(ref.width===96 && ref.height===64 && ref.dataUrl.startsWith('data:image/png;base64,'),'Reference format decode failed');}
 let rejected=false;try{await prepareReference(new File(['not an image'],'bad.png',{type:'image/png'}));}catch(e){rejected=true;}check(rejected,'Invalid image accepted');
 const input=document.getElementById('reference-files'),prompt=document.getElementById('prompt');prompt.value='keep drop prompt';
 {
  prompt.value='@';prompt.focus();prompt.setSelectionRange(1,1);prompt.dispatchEvent(new Event('input',{bubbles:true}));
  const sourceOptions=document.querySelectorAll('.reference-option');check(sourceOptions.length===1 && sourceOptions[0].textContent.includes('@当前画面') && !sourceOptions[0].querySelector('img'),'Current PS image is unavailable without uploaded references or pretends to be a cached screenshot');
  prompt.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}));
  check(prompt.value==='@当前画面 ' && prompt.querySelector('.prompt-reference[data-source=current] .current-image-icon') && document.getElementById('reference-mentions').hidden,'Current image choice did not insert its distinct inline label');
  prompt.dispatchEvent(new KeyboardEvent('keydown',{key:'z',ctrlKey:true,bubbles:true,cancelable:true}));check(prompt.value==='@','Current image label cannot be undone');
  prompt.dispatchEvent(new KeyboardEvent('keydown',{key:'y',ctrlKey:true,bubbles:true,cancelable:true}));check(prompt.value==='@当前画面 ','Current image label cannot be redone');
  prompt.value='@当前画面';prompt.focus();prompt.setSelectionRange(prompt.value.length,prompt.value.length);prompt.dispatchEvent(new MouseEvent('click',{bubbles:true}));prompt.setRangeText('保留构图');prompt.dispatchEvent(new InputEvent('input',{inputType:'insertText',bubbles:true}));
  check(prompt.value==='@当前画面保留构图' && document.getElementById('reference-mentions').hidden,'Typing after the current image label reopens autocomplete');
  prompt.value='保留 @当前画面 的构图';await document.getElementById('generate').onclick();check(document.getElementById('reference-list').children.length===0,'Current image created an uploaded attachment');
  chrome.webview.postMessage({command:'test-mention-pass',label:'current Photoshop source is available without attachments, inserts a distinct PS label, supports undo/redo, and submits without adding or capturing an uploaded image'});
  prompt.value='keep drop prompt';
 }
 const drop=async(files,target=document,ready=true)=>{const dt=new DataTransfer();for(const f of files)dt.items.add(f);const e=new DragEvent('drop',{dataTransfer:dt,bubbles:true,cancelable:true});check(!target.dispatchEvent(e),'File drop was not prevented');if(ready)await wait(()=>!input.disabled);return dt;};
 const dt=new DataTransfer();dt.items.add(await file(96,64,'image/png','product.png'));
 prompt.dispatchEvent(new DragEvent('dragenter',{dataTransfer:dt,bubbles:true,cancelable:true}));prompt.dispatchEvent(new DragEvent('dragover',{dataTransfer:dt,bubbles:true,cancelable:true}));
 check(!document.getElementById('reference-drop').hidden,'Drop hint missing');check(innerHeight===264,'Hover resized the taskbar before drop');
 await drop([dt.files[0]],prompt);
 check(document.querySelectorAll('.reference-card').length===1 && !document.getElementById('references-panel').hidden,'Single drop did not add/open references');check(prompt.value==='keep drop prompt','Drop overwrote prompt');
 const jpeg=await file(80,120,'image/jpeg','material.jpg');
 await drop([new File([jpeg],'material.jpg',{type:''})]);
 check(document.querySelectorAll('.reference-card').length===2,'Empty-MIME file was not imported');
 check(document.getElementById('reference-drop').hidden,'Drop overlay remained after import');
 await drop([jpeg,await file(70,90,'image/jpeg','material-2.jpg')]);check(document.querySelectorAll('.reference-card').length===4,'Valid multi-file drop failed');document.querySelectorAll('.reference-card')[3].querySelector('button').click();document.querySelectorAll('.reference-card')[2].querySelector('button').click();
 await drop([await file(20,20,'image/png','valid.png'),new File(['bad'],'invalid.txt',{type:'text/plain'})]);check(document.querySelectorAll('.reference-card').length===2,'Mixed invalid drop was partially added');
 await drop([jpeg,await file(70,90,'image/jpeg','extra-2.jpg'),await file(70,90,'image/jpeg','extra-3.jpg')]);check(document.querySelectorAll('.reference-card').length===5,'Fifth valid reference was incorrectly blocked by the retired four-image cap');
 for(let i=4;i>=2;i--)document.querySelectorAll('.reference-card')[i].querySelector('button').click();
 chrome.webview.postMessage({command:'test-status',busy:true});await wait(()=>input.disabled);
 check(document.querySelector('.status-row').scrollWidth<=document.querySelector('.status-row').clientWidth,'Streaming progress, count and pending controls overflow taskbar');
 await drop([jpeg],document,false);check(document.querySelectorAll('.reference-card').length===2,'Busy drop changed references');
 chrome.webview.postMessage({command:'test-status',busy:false});await wait(()=>!input.disabled);
 const picked=new DataTransfer();picked.items.add(await file(20,20,'image/png','picker.png'));input.files=picked.files;await input.onchange();check(document.querySelectorAll('.reference-card').length===3,'Picker stopped working after drops');document.querySelectorAll('.reference-card')[2].querySelector('button').click();
 let cards=document.querySelectorAll('.reference-card');check(cards.length===2,'Reference cards missing');
 for(const img of document.querySelectorAll('.reference-card img'))await img.decode();
 check(!document.querySelector('.reference-card select,.reference-card textarea,.reference-heading'),'Old reference form returned');
 await wait(()=>innerHeight===264);
 const strip=document.getElementById('references-panel'),stripHeight=strip.getBoundingClientRect().height,cardWidth=cards[0].getBoundingClientRect().width;check(stripHeight>=24 && stripHeight<=52 && cardWidth>=24 && cardWidth<=52,'Reference strip is not compact '+stripHeight+'x'+cardWidth);
 check(document.querySelectorAll('.reference-number')[0].textContent==='1' && document.querySelectorAll('.reference-number')[1].textContent==='2','Thumbnail numbers mismatch the reference payload');
 const picker=document.getElementById('reference-mentions'),options=()=>Array.from(document.querySelectorAll('.reference-option'));
 let submitted=0;chrome.webview.addEventListener('message',e=>{if(e.data.testGenerated)submitted++;});
 const mention=(value,caret=value.length)=>{prompt.focus();prompt.value=value;prompt.setSelectionRange(caret,caret);prompt.dispatchEvent(new Event('input',{bubbles:true}));};
 const key=(name,extra={})=>prompt.dispatchEvent(new KeyboardEvent('keydown',{key:name,bubbles:true,cancelable:true,...extra}));
 const pass=label=>chrome.webview.postMessage({command:'test-mention-pass',label});
 check(prompt.isContentEditable,'Prompt does not support inline image references');
 check(getComputedStyle(document.getElementById('references-open')).display==='none','Standalone footer @ button is still visible');
 prompt.value='before after';prompt.focus();prompt.setSelectionRange(7,7);cards[1].querySelector('.reference-mention').click();
 check(prompt.value==='before @参考图2 after' && prompt.querySelectorAll('.prompt-reference img').length===1 && prompt.querySelector('.prompt-reference img').src===cards[1].querySelector('img').src,'Thumbnail @ did not insert the correct preview at the saved caret');
 check(prompt.selectionStart==='before @参考图2 '.length && prompt.selectionEnd===prompt.selectionStart && submitted===0,'Mention insertion lost the caret or submitted generation');
 prompt.value='@参考图1';prompt.focus();prompt.setSelectionRange(prompt.value.length,prompt.value.length);prompt.dispatchEvent(new MouseEvent('click',{bubbles:true}));check(picker.hidden,'Clicking directly after an image label opened the reference list');
 prompt.querySelector('.prompt-reference').dispatchEvent(new MouseEvent('click',{bubbles:true}));check(picker.hidden,'Clicking the image label opened the reference list');
 prompt.setRangeText('保留原有材质');prompt.dispatchEvent(new InputEvent('input',{inputType:'insertText',data:'保留原有材质',bubbles:true}));check(picker.hidden && prompt.value==='@参考图1保留原有材质','Typing immediately after a reference was interpreted as an @ query');
 prompt.setRangeText('@');prompt.dispatchEvent(new InputEvent('input',{inputType:'insertText',data:'@',bubbles:true}));check(!picker.hidden && options().length===3,'A genuinely new @ after a reference stopped working');key('Escape');
 prompt.value='before after';prompt.focus();prompt.setSelectionRange(7,7);cards[1].querySelector('.reference-mention').click();
 pass('clicking a reference or typing immediately after it never reopens autocomplete; a newly typed @ still opens it');
 key('z',{ctrlKey:true});check(prompt.value==='before after','Inline mention insertion cannot be undone: '+JSON.stringify(prompt.value));key('y',{ctrlKey:true});check(prompt.value==='before @参考图2 after','Inline mention redo failed');
 prompt.value='test ';prompt.focus();prompt.setSelectionRange(5,5);const pasted=new DataTransfer();pasted.setData('text/plain','plain\ntext <safe>');prompt.dispatchEvent(new ClipboardEvent('paste',{clipboardData:pasted,bubbles:true,cancelable:true}));check(prompt.value==='test plain\ntext <safe>' && !prompt.querySelector('safe'),'Plain text paste lost newlines or inserted HTML');
 const imagePaste=new DataTransfer();imagePaste.items.add(await file(96,64,'image/png','clipboard.png'));
 prompt.dispatchEvent(new ClipboardEvent('paste',{clipboardData:imagePaste,bubbles:true,cancelable:true}));await wait(()=>!input.disabled && document.querySelectorAll('.reference-card').length===3);check(prompt.value==='test plain\ntext <safe>','Pasting a reference overwrote the prompt');document.querySelectorAll('.reference-remove')[2].click();cards=document.querySelectorAll('.reference-card');
 pass('real WebView thumbnail @ inserts an inline preview at the caret with undo/redo; text and image paste remain distinct');
 document.getElementById('references-open').click();
 mention('use @');check(!picker.hidden && options().length===3 && options()[0].textContent.includes('@当前画面'),'@ picker missing current image or actual reference images');
 check(options()[1].querySelector('img').src===cards[0].querySelector('img').src && options()[2].textContent.includes('material.jpg'),'Mention thumbnail or filename mismatches the attachment');
 key('ArrowDown');key('ArrowDown');key('Enter');check(prompt.value==='use @参考图2 ' && picker.hidden && submitted===0,'Keyboard selection submits or inserts the wrong reference');
 check(prompt.querySelector('.prompt-reference img').src===cards[1].querySelector('img').src,'Keyboard mention omitted its inline image preview');
 mention('use @prod then preserve this','use @prod'.length);check(options().length===1,'Filename filtering failed');options()[0].click();
 check(prompt.value==='use @参考图1 then preserve this' && prompt.selectionStart==='use @参考图1'.length && picker.hidden,'Mouse selection lost caret/trailing text or reopened the picker');
 pass('real WebView @ picker shows actual thumbnails, filters filenames, inserts by keyboard or click, preserves suffix/caret and never generates on Enter');
 mention('use @');prompt.dispatchEvent(new CompositionEvent('compositionstart'));key('Enter',{isComposing:true});check(picker.hidden && prompt.value==='use @','IME confirmation selected a reference');prompt.dispatchEvent(new CompositionEvent('compositionend'));check(!picker.hidden,'Picker did not resume after IME');key('Escape');check(picker.hidden && prompt.value==='use @','Escape changed the prompt');
 mention('use @no-match');check(!picker.hidden && options().length===0 && picker.textContent.includes('没有匹配'),'No-match state missing');key('Escape');
 mention('use ＠');check(options().length===3,'Fullwidth @ did not open picker');key('Escape');
 mention('保留 @当前');check(options().length===1 && options()[0].textContent.includes('@当前画面'),'Current image search was not distinct from uploaded references');key('Enter');check(prompt.value==='保留 @当前画面 ' && prompt.querySelector('.prompt-reference[data-source=current]'),'Searching current image inserted a numbered reference');
 prompt.setRangeText('参考 @参考图2 的光影');prompt.dispatchEvent(new Event('input',{bubbles:true}));check(prompt.value==='保留 @当前画面 参考 @参考图2 的光影' && prompt.querySelectorAll('.prompt-reference').length===2,'Current and uploaded image labels cannot coexist');
 pass('current-image search and inline labels remain distinct while composing a prompt with uploaded references');
 for(const [width,height] of [[620,264],[820,264],[1200,206],[1600,200]]){chrome.webview.postMessage({command:'test-size',width,height});await wait(()=>innerWidth===width&&innerHeight===height);mention('use @');const rect=picker.getBoundingClientRect();check(rect.top>=0 && rect.right<=innerWidth && rect.bottom<=innerHeight && picker.scrollWidth<=picker.clientWidth,'Mention popup clipped at '+width+'x'+height);key('Escape');}
 chrome.webview.postMessage({command:'test-size',width:820,height:264});await wait(()=>innerWidth===820&&innerHeight===264);
 pass('real WebView mentions handle Chinese IME, fullwidth @, Escape, empty search and 620/820 px popup bounds');
 mention('use @');chrome.webview.postMessage({command:'test-status',busy:true});await wait(()=>input.disabled);check(picker.hidden,'Busy transition left mention popup interactive');chrome.webview.postMessage({command:'test-status',busy:false});await wait(()=>!input.disabled);
 mention('use @');chrome.webview.postMessage({command:'test-appearance',appearance:'classic'});await wait(()=>document.documentElement.dataset.ui==='classic');check(!picker.hidden && options().length===3,'Classic switch lost the picker');chrome.webview.postMessage({command:'test-appearance',appearance:'ios'});await wait(()=>document.documentElement.dataset.ui==='ios');
 const saved=new Promise(resolve=>{const handler=e=>{if(e.data.mentionPreviewSaved){chrome.webview.removeEventListener('message',handler);resolve();}};chrome.webview.addEventListener('message',handler);});chrome.webview.postMessage({command:'test-mention-preview'});await saved;key('Escape');
 const count=document.getElementById('count');check([...count.options].map(o=>o.value).join(',')==='1,2,3,4','Count options incorrect');count.value='4';
 document.getElementById('prompt').value='test prompt @当前画面 @参考图1 @参考图2';await document.getElementById('generate').onclick();
 check(document.querySelector('.status-row').scrollWidth<=document.querySelector('.status-row').clientWidth,'Taskbar overflow');
 check(document.getElementById('references-panel').scrollWidth<=820,'Reference panel overflow');
 cards[0].querySelector('button').click();check(document.querySelectorAll('.reference-card').length===1,'Remove reference failed');
 check(document.querySelector('.reference-number').textContent==='1' && prompt.value.includes('（参考图已移除）') && prompt.querySelector('.prompt-reference[data-reference-id=""1""] img').src===document.querySelector('.reference-card img').src,'Removing an attachment did not compact ordinals and preserve the surviving image');const beforeMissing=submitted;await document.getElementById('generate').onclick();check(submitted===beforeMissing && document.getElementById('status').textContent.includes('已移除的参考图'),'Deleted reference silently retargeted or submitted');
 await drop([await file(20,20,'image/png','replacement.png')]);check(document.querySelectorAll('.reference-number')[1].textContent!=='1','New attachment reused a stale label');await document.getElementById('generate').onclick();check(submitted===beforeMissing,'Adding a new image retargeted a deleted mention');
 pass('real WebView blocks removed references before generation, compacts ordinals without rebinding on removal/re-add, hides on busy and supports both appearances');
 while(document.querySelector('.reference-remove'))document.querySelector('.reference-remove').click();await wait(()=>innerHeight===264);check(document.getElementById('reference-list').children.length===0 && !document.getElementById('reference-add').hidden,'Removing the last image lost the add button');
 check(prompt.querySelector('.prompt-reference[data-source=current]'),'Removing uploaded references invalidated the current image label');
 pass('composer keeps a stable 264 px host during reference add/remove and retains the empty-state add button');
 const mask=document.createElement('canvas');mask.width=3000;mask.height=2000;const mc=mask.getContext('2d');mc.fillRect(0,0,3000,2000);mc.clearRect(1500,500,500,1000);
 for(const [w,h] of [[4096,2730],[320,240]]){
  const c=document.createElement('canvas');c.width=w;c.height=h;const ctx=c.getContext('2d');ctx.fillStyle='#426da1';ctx.fillRect(0,0,w,h);
  const complete=new Promise(resolve=>{const done=e=>{if(e.data.testCompositionComplete){chrome.webview.removeEventListener('message',done);resolve();}};chrome.webview.addEventListener('message',done);});
  chrome.webview.postMessage({command:'test-compose',data:{image:c.toDataURL('image/png'),mask:mask.toDataURL('image/png')}});await complete;
 }
 chrome.webview.postMessage({command:'test-complete'});
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.message});}})();";}
}
