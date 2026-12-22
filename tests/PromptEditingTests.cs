using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class PromptEditingTests : Form {
    readonly string root;
    readonly bool baseline;
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    int failures,passes;
    string nativeTaskbarPrompt;
    protected override bool ShowWithoutActivation {get{return true;}}
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new PromptEditingTests(args[0],args.Length>1 && args[1]=="--baseline"));}
    PromptEditingTests(string path,bool oldVersion){
        baseline=oldVersion;root=Path.GetFullPath(path);StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ShowInTaskbar=false;ClientSize=new Size(820,264);Controls.Add(web);
        Load+=async delegate{try{await Run();}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}finally{Console.WriteLine("RESULT: "+passes+" PASS / "+failures+" FAIL");if(failures>0)Environment.ExitCode=1;Close();}};
    }
    async Task<string> Eval(string code){return await web.CoreWebView2.ExecuteScriptAsync(code);}
    async Task Until(string code){for(int i=0;i<250;i++){if(await Eval("Boolean("+code+")")=="true")return;await Task.Delay(20);}throw new Exception("Readiness timeout: "+code);}
    async Task Check(string condition,string label){if(await Eval("Boolean("+condition+")")=="true"){passes++;Console.WriteLine("PASS: "+label);}else{failures++;Console.WriteLine("FAIL: "+label+"; state="+await Eval("JSON.stringify({value:p.value,start:p.selectionStart,end:p.selectionEnd,html:p.innerHTML})"));}Console.Out.Flush();}
    async Task Set(string value,int start,int end){await Eval("p.value="+Json.Encode(value)+";p.focus();p.setSelectionRange("+start+","+end+");");}
    async Task Key(string key,string code,int number,int modifiers=0){
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",Json.Encode(new{type="keyDown",key=key,code=code,windowsVirtualKeyCode=number,nativeVirtualKeyCode=number,modifiers=modifiers}));
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",Json.Encode(new{type="keyUp",key=key,code=code,windowsVirtualKeyCode=number,nativeVirtualKeyCode=number,modifiers=modifiers}));
        await Task.Delay(25);
    }
    async Task Mouse(string selector){
        var point=Json.Object(await Eval("(()=>{const r=document.querySelector("+Json.Encode(selector)+").getBoundingClientRect();return{x:r.left+r.width/2,y:r.top+r.height/2}})()"));
        double x=Convert.ToDouble(point["x"]),y=Convert.ToDouble(point["y"]);
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type="mousePressed",x=x,y=y,button="left",clickCount=1}));
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type="mouseReleased",x=x,y=y,button="left",clickCount=1}));await Task.Delay(25);
    }
    void Message(object sender,CoreWebView2WebMessageReceivedEventArgs args){
        var message=Json.Object(args.WebMessageAsJson);string command=Json.Str(message,"command");object value=true;
        if(command=="init")value=new{settings=new{baseUrl="https://example.com/v1",imageModel="gemini-nano-banana-2.1",imageProtocol="gemini",resolution="auto"},models=ModelCatalog.Presets,panel=new{pinned=true}};
        if(command=="ui-init")value=new{appearance="ios",theme="dark",taskbar=new{prompt="",count="1",workflow="",mode="auto",promptMode="direct"}};
        if(command=="ui-taskbar")nativeTaskbarPrompt=Json.Str((System.Collections.Generic.Dictionary<string,object>)message["data"],"prompt");
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(message,"id"),ok=true,value=value}));
    }
    async Task Run(){
        Directory.CreateDirectory(Path.Combine(root,"test-results","prompt-editing"));
        var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"test-results","prompt-editing","webview-profile"));await web.EnsureCoreWebView2Async(environment);
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,baseline?"dist/AI-Fill/web":"web"),CoreWebView2HostResourceAccessKind.DenyCors);web.CoreWebView2.WebMessageReceived+=Message;
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.enable","{}");await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.setCacheDisabled","{\"cacheDisabled\":true}");
        web.Source=new Uri("https://ps-ai-canvas.local/index.html");await Until("document.readyState==='complete' && document.getElementById('prompt') && document.getElementById('prompt').isContentEditable");
        await Eval("window.p=document.getElementById('prompt');");await Task.Delay(120);
        await Set("@当前画面",5,5);await Key("Backspace","Backspace",8);await Check("p.value===''","Current-image-only label deletes with one trusted Backspace");
        await Set("@当前画面",0,0);await Key("Delete","Delete",46);await Check("p.value===''","Current-image-only label deletes with one trusted Delete");
        await Set("@当前画面 ",6,6);await Key("Backspace","Backspace",8);await Key("Backspace","Backspace",8);await Check("p.value===''","Trailing space and current-image label delete in two trusted Backspaces");
        await Set("@当前画面",0,5);await Key("Backspace","Backspace",8);await Check("p.value===''","Selected current-image label deletes with trusted Backspace");
        await Set("@当前画面",0,5);await Key("Delete","Delete",46);await Check("p.value===''","Selected current-image label deletes with trusted Delete");
        await Set("@当前画面",5,5);await Mouse(".prompt-reference");await Key("Backspace","Backspace",8);await Check("p.value===''","Clicking a current-image label then Backspace removes it");
        await Set("前@当前画面后",6,6);await Key("Backspace","Backspace",8);await Check("p.value==='前后' && p.selectionStart===1 && p.selectionEnd===1","Atomic Backspace preserves Chinese surrounding text and the caret");
        await Set("prefix @当前画面 suffix",7,7);await Key("Delete","Delete",46);await Check("p.value==='prefix  suffix' && p.selectionStart===7","Atomic Delete preserves English surrounding text and the caret");
        await Key("z","KeyZ",90,2);await Check("p.value==='prefix @当前画面 suffix' && p.querySelectorAll('.prompt-reference').length===1","Atomic deletion is restored as an image label by Ctrl+Z");
        await Key("y","KeyY",89,2);await Check("p.value==='prefix  suffix' && !p.querySelector('.prompt-reference')","Ctrl+Y reapplies atomic deletion");
        await Set("前 @当前画面 后",11,11);await Key("a","KeyA",65,2);await Key("Backspace","Backspace",8);await Check("p.value===''","Trusted Ctrl+A then Backspace empties all text and labels");
        await Set("前 @当前画面 后",11,11);await Key("a","KeyA",65,2);await Key("Delete","Delete",46);await Check("p.value===''","Trusted Ctrl+A then Delete empties all text and labels");
        await Set("@当前画面",5,5);await Eval("p.dispatchEvent(new CompositionEvent('compositionstart',{bubbles:true}));window.imeKey=new KeyboardEvent('keydown',{key:'Backspace',isComposing:true,bubbles:true,cancelable:true});p.dispatchEvent(imeKey);window.imeDelete=new InputEvent('beforeinput',{inputType:'deleteContentBackward',isComposing:true,bubbles:true,cancelable:true});p.dispatchEvent(imeDelete);");
        await Check("p.value==='@当前画面' && !imeKey.defaultPrevented && !imeDelete.defaultPrevented","Composition Backspace and beforeinput reach the IME without plugin deletion");await Eval("p.dispatchEvent(new CompositionEvent('compositionend',{data:'',bubbles:true}));");
        await Set("@当前画面",5,5);await Eval("window.ime229=new KeyboardEvent('keydown',{key:'Backspace',keyCode:229,bubbles:true,cancelable:true});p.dispatchEvent(ime229);");await Check("p.value==='@当前画面' && !ime229.defaultPrevented","IME keyCode 229 is not intercepted as a deletion shortcut");
        await Eval(@"window.referenceFixtureReady=false;(async()=>{const c=document.createElement('canvas');c.width=16;c.height=16;c.getContext('2d').fillRect(0,0,16,16);const blob=await new Promise(resolve=>c.toBlob(resolve,'image/png'));const data=new DataTransfer();data.items.add(new File([blob],'one.png',{type:'image/png'}));data.items.add(new File([blob],'two.png',{type:'image/png'}));document.dispatchEvent(new DragEvent('drop',{dataTransfer:data,bubbles:true,cancelable:true}));window.referenceFixtureReady=true;})()");
        await Until("referenceFixtureReady && document.querySelectorAll('.reference-card').length===2 && !document.getElementById('reference-files').disabled");
        await Set("左 @当前画面 middle @参考图1 / @参考图2 尾",21,21);await Check("p.querySelectorAll('.prompt-reference').length===3","Current image and two real uploaded fixture images render together");
        const string mixed="左 @当前画面 middle @参考图1 / @参考图2 尾";
        int first=mixed.IndexOf("@参考图1"),second=mixed.IndexOf("@参考图2");
        await Set(mixed,first+5,first+5);await Key("Backspace","Backspace",8);await Check("p.value==="+Json.Encode(mixed.Replace("@参考图1",""))+" && p.querySelectorAll('.prompt-reference').length===2","Backspace removes only the chosen uploaded reference from a mixed prompt");
        await Set(mixed,second,second);await Key("Delete","Delete",46);await Check("p.value==="+Json.Encode(mixed.Replace("@参考图2",""))+" && p.querySelectorAll('.prompt-reference').length===2","Delete removes only the chosen second uploaded reference");
        await Set("a@当前画面b@参考图1c",3,9);await Key("Backspace","Backspace",8);await Check("p.value==='ac' && !p.querySelector('.prompt-reference')","Partial selection boundaries expand over both atomic image labels");
        await Set("@当前画面@参考图1@参考图2",10,10);await Key("Backspace","Backspace",8);await Check("p.value==='@当前画面@参考图2' && p.querySelectorAll('.prompt-reference').length===2","Adjacent references delete individually without whitespace separators");
        await Set(mixed,mixed.Length,mixed.Length);await Key("a","KeyA",65,2);await Key("Delete","Delete",46);await Check("p.value==='' && !p.querySelector('.prompt-reference')","Ctrl+A and Delete remove mixed text and every kind of reference");
        await Set("前abc后",4,4);await Key("Backspace","Backspace",8);await Check("p.value==='前ab后'","Ordinary text keeps native Backspace behavior");
        const string words="alpha @当前画面 beta";
        await Set(words,words.Length,words.Length);await Key("Backspace","Backspace",8,2);await Check("p.value==='alpha @当前画面 '","Ctrl+Backspace deletes the trailing word while preserving the image reference");
        await Set(words,0,0);await Key("Delete","Delete",46,2);await Check("p.value===' beta'","Ctrl+Delete preserves Chromium's word target range including an adjacent image atom");
        await Set("alpha @当前画面",11,11);await Key("Backspace","Backspace",8,2);await Check("p.value==='alpha '","Ctrl+Backspace removes an adjacent atomic reference without truncating its label");
        await Set("A😀B",3,3);await Key("Backspace","Backspace",8);await Check("p.value==='AB'","Native Backspace deletes an entire emoji rather than one surrogate");
        await Set("😀@当前画面",7,7);await Key("Backspace","Backspace",8);await Check("p.value==='😀'","Deleting an atomic reference preserves an adjacent emoji");await Key("Backspace","Backspace",8);await Check("p.value===''","Emoji after atomic deletion retains normal native editing");
        await Set("行1\n@当前画面\n行3",8,8);await Key("Backspace","Backspace",8);await Check("p.value==='行1\\n\\n行3'","Atomic deletion preserves intentional multiline whitespace");
        await Set("行1\n",3,3);await Check("p.value==='行1\\n'","Explicit trailing text newline remains part of the prompt");
        await Set("@当前画面\n",6,6);await Check("p.value==='@当前画面\\n'","Explicit trailing newline after a label is not treated as a browser placeholder");
        await Set("@当前画面",5,5);await Mouse(".prompt-reference");await Key("Delete","Delete",46);await Check("p.value===''","Clicking a current-image label then Delete removes it");
        if(baseline)return;
        await Set("前 @当前画面 中 @参考图1 后",2,2);await Check("p.querySelectorAll('.prompt-reference-remove').length===2","Every inline image reference has an explicit remove button");
        await Mouse(".prompt-reference[data-source=current] .prompt-reference-remove");await Check("p.value==='前  中 @参考图1 后' && p.selectionStart===2 && p.querySelectorAll('.prompt-reference').length===1","Trusted remove-button click removes only its own label and keeps the caret");
        await Key("z","KeyZ",90,2);await Check("p.value==='前 @当前画面 中 @参考图1 后' && p.querySelectorAll('.prompt-reference').length===2","Remove-button deletion supports Ctrl+Z");
        await Key("y","KeyY",89,2);await Check("p.value==='前  中 @参考图1 后'","Remove-button deletion supports Ctrl+Y");
        await Mouse(".prompt-reference-remove");await Check("p.value==='前  中  后' && !p.querySelector('.prompt-reference')","Uploaded-reference remove button leaves surrounding text intact");
        await Set("@当前画面",5,5);await Eval("p.disabled=true;p.querySelector('.prompt-reference-remove').click();");await Check("p.value==='@当前画面'","Disabled editor rejects reference remove-button clicks");await Eval("p.disabled=false;");
        await Set("@当前画面",5,5);await Eval("p.readOnly=true;p.querySelector('.prompt-reference-remove').click();");await Check("p.value==='@当前画面'","Read-only editor rejects reference remove-button clicks");await Eval("p.readOnly=false;");
        await Set("@当前画面",5,5);await Eval("p.disabled=true;");await Key("Backspace","Backspace",8);await Check("p.value==='@当前画面'","Disabled editor does not delete an inline label with Backspace");await Eval("p.disabled=false;");
        await Set("@当前画面",0,0);await Eval("p.readOnly=true;");await Key("Delete","Delete",46);await Check("p.value==='@当前画面'","Read-only editor does not delete an inline label with Delete");await Eval("p.readOnly=false;");
        await Check("document.querySelectorAll('.reference-card').length===2","Deleting prompt mentions preserves the uploaded reference images");
        await Set("@当前画面",5,5);await Eval("p.dispatchEvent(new Event('input',{bubbles:true}));");await Task.Delay(300);
        if(nativeTaskbarPrompt!="@当前画面")throw new Exception("Keyboard draft precondition did not persist the semantic current-image label");
        await Key("Backspace","Backspace",8);await Task.Delay(300);await Eval("window.nativeDraft="+Json.Encode(nativeTaskbarPrompt)+";");
        await Check("JSON.parse(localStorage.getItem('ai-fill-taskbar-draft')).prompt==='' && nativeDraft==='' && !nativeDraft.includes('×')","Keyboard deletion persists an empty prompt to local draft and debounced native ui-taskbar");
        await Set("@当前画面",5,5);await Eval("p.dispatchEvent(new Event('input',{bubbles:true}));");await Task.Delay(300);
        if(nativeTaskbarPrompt!="@当前画面")throw new Exception("Remove-button draft precondition included display text or missed the semantic current-image label");
        await Mouse(".prompt-reference-remove");await Task.Delay(300);await Eval("window.nativeDraft="+Json.Encode(nativeTaskbarPrompt)+";");
        await Check("JSON.parse(localStorage.getItem('ai-fill-taskbar-draft')).prompt==='' && nativeDraft==='' && !nativeDraft.includes('×')","Remove-button deletion persists an empty prompt to local draft and debounced native ui-taskbar");
        const string natural="使用图1，参考图2，@图1，＠参考图2，图99，图0，图10";
        await Set(natural,natural.Length,natural.Length);
        await Check("p.value==='使用图1，参考图2，@图1，＠参考图2，图99，图0，图10' && p.querySelectorAll('.prompt-reference').length===4 && p.querySelector('[data-label=\"图1\"] img').src===document.querySelector('.reference-card img').src","Natural and fullwidth image labels show their actual thumbnails while preserving the exact prompt and unknown ordinals");
        await Set("",0,0);await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText","{\"text\":\"图1图2\"}");
        await Check("p.value==='图1图2' && p.querySelectorAll('.prompt-reference').length===2 && p.selectionStart===4","Trusted text input automatically previews adjacent natural image labels without moving the caret");
        await Key("Backspace","Backspace",8);await Check("p.value==='图1' && p.querySelectorAll('.prompt-reference').length===1","One trusted Backspace removes a whole natural thumbnail without truncating the other reference");
        await Key("z","KeyZ",90,2);await Check("p.value==='图1图2' && p.querySelectorAll('.prompt-reference').length===2","Natural thumbnail deletion supports undo with the original raw labels");
        await Eval("p.setSelectionRange(0,p.value.length);window.clip=new DataTransfer();p.dispatchEvent(new ClipboardEvent('copy',{clipboardData:clip,bubbles:true,cancelable:true}));");
        await Check("clip.getData('text/plain')==='图1图2'","Copying natural thumbnails yields clean image labels without preview markup or delete buttons");
        await Set("",0,0);await Eval("p.dispatchEvent(new CompositionEvent('compositionstart'));p.textContent='图1图2';p.setSelectionRange(4,4);p.dispatchEvent(new InputEvent('input',{bubbles:true,isComposing:true}));");
        await Check("p.value==='图1图2' && !p.querySelector('.prompt-reference')","IME composition retains its live text until the candidate is committed");
        await Eval("p.dispatchEvent(new CompositionEvent('compositionend'));p.dispatchEvent(new InputEvent('input',{bubbles:true}));");
        await Check("p.value==='图1图2' && p.querySelectorAll('.prompt-reference').length===2 && p.selectionStart===4","Committed IME labels automatically become thumbnails with the caret at the same text position");
    }
}
