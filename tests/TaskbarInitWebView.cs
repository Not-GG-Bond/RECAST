using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Packaged page, actual production message receivers and host draft methods.
// Only this fixture's local ui-init reply is delayed; no Photoshop or provider.
class TaskbarInitWebView : Form {
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    readonly string root,output,file;
    readonly FillBar host=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));
    string initId; object initValue; int passes,failures,saves; readonly List<string> commands=new List<string>();
    [STAThread] static void Main(string[] args){
        using(var log=new StreamWriter(args[2],false,System.Text.Encoding.UTF8){AutoFlush=true}){
            Console.SetOut(log);Console.SetError(log);Application.EnableVisualStyles();Application.Run(new TaskbarInitWebView(args[0],args[1]));
        }
    }
    TaskbarInitWebView(string source,string artifacts){
        root=Path.GetFullPath(source);output=Path.GetFullPath(artifacts);file=Path.Combine(output,"taskbar.json");
        StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ShowInTaskbar=false;ClientSize=new Size(640,640);Controls.Add(web);
        Load+=async delegate{try{await Run();}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}finally{Close();}};
    }
    object Call(string name,object value){return typeof(FillBar).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(host,new[]{value});}
    void Save(object draft){typeof(FillBar).GetMethod("AtomicWrite",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new[]{(object)file,Json.Encode(Call("MoveRepairDraft",Json.Object(Json.Encode(draft))))});saves++;}
    Dictionary<string,object> Read(){return File.Exists(file)?Json.Object(File.ReadAllText(file)):null;}
    void Reply(string id,object value){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=id,ok=true,value=value}));}
    void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){
        var m=Json.Object(e.WebMessageAsJson);string cmd=Json.Str(m,"command"),id=Json.Str(m,"id");commands.Add(cmd);object value=true;
        try{
            var data=m.ContainsKey("data")?m["data"] as Dictionary<string,object>:new Dictionary<string,object>();
            if(cmd=="init")value=new{settings=new{baseUrl="https://example.invalid/v1",imageModel="gemini-nano-banana-2.1",imageProtocol="gemini",resolution="auto",colorPreset="none"},models=ModelCatalog.Presets,panel=new{pinned=false},references=new object[0]};
            else if(cmd=="ui-init"){initId=id;initValue=new{appearance="ios",theme="dark",taskbar=Call("RestoreMoveRepairDraft",Read())};return;}
            else if(cmd=="ui-taskbar")Save(data);
            else if(cmd=="update-state")value=new{currentVersion="test",state="unconfigured"};
            else if(cmd=="generate"||cmd.Contains("capture")||cmd.Contains("clipboard")||cmd=="settings"||cmd=="move-repair-begin")throw new Exception("Forbidden external action: "+cmd);
            Reply(id,value);
        }catch(Exception x){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=id,ok=false,error=x.ToString()}));}
    }
    async Task<string> Eval(string code){return await web.CoreWebView2.ExecuteScriptAsync(code);}
    async Task Until(string code){for(int i=0;i<200;i++){if(await Eval("Boolean("+code+")")=="true")return;await Task.Delay(25);}throw new Exception("Timed out: "+code+"; errors="+await Eval("JSON.stringify(uiErrors)"));}
    void Check(bool ok,string label){Console.WriteLine((ok?"PASS: ":"FAIL: ")+label);if(ok)passes++;else failures++;}
    async Task Check(string code,string label){Check(await Eval("Boolean("+code+")")=="true",label);}
    async Task Insert(string text){await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",Json.Encode(new{text=text}));}
    async Task ClickQuantity(string selector){
        var point=Json.Object(await Eval("(()=>{const e=document.querySelector("+Json.Encode(selector)+");const r=e.getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2};})()"));
        foreach(string type in new[]{"mousePressed","mouseReleased"})await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type=type,x=point["x"],y=point["y"],button="left",clickCount=1}));
    }
    async Task Run(){
        Save(new{prompt="OLD HOST PROMPT",count="4",countExplicit=true,mode="expand",promptMode="direct",workflow="product-lighting",productSkillCounts=new Dictionary<string,int>{{"remove-product",4},{"product-lighting",3},{"move-repair",1}}});
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(output,"profile"));await web.EnsureCoreWebView2Async(env);
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.uiErrors=[];window.trustedInputs=[];window.draftRestored=0;window.quantityClicks=[];window.clearClicks=[];document.addEventListener('click',e=>{if(e.target.matches('.composer-counts button'))quantityClicks.push({value:e.target.value,trusted:e.isTrusted});if(e.target.closest('#draft-clear'))clearClicks.push({trusted:e.isTrusted,epoch:Date.now()});});addEventListener('error',e=>uiErrors.push(e.message));addEventListener('unhandledrejection',e=>uiErrors.push(String(e.reason)));document.addEventListener('taskbar-draft-restored',()=>draftRestored++);document.addEventListener('input',e=>trustedInputs.push({id:e.target.id,trusted:e.isTrusted,value:e.target.value,epoch:Date.now()}));");
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
        web.CoreWebView2.WebMessageReceived+=Message;web.Source=new Uri("https://ps-ai-canvas.local/index.html");
        await Until("window.aiFillUpdateSnapshot&&!document.getElementById('generate').disabled");
        Check(initId!=null,"actual packaged page awaits withheld native ui-init receipt");
        await Eval("aiFillLayout.setWorkflow('remove-product');document.getElementById('composer-quantity').click();");
        await Check("draftRestored===0&&!document.getElementById('composer-quantity').disabled&&!document.querySelector('.composer-counts button[value=\"2\"]').disabled&&!document.getElementById('taskbar-quantity-panel').hidden","actual quantity button remains available after ordinary init while draft reply is pending");
        await ClickQuantity(".composer-counts button[value='2']");
        await Check("quantityClicks.some(x=>x.value==='2'&&x.trusted)&&aiFillProductSkills.count('remove-product')===2","trusted pointer selects default two through the production quantity button handler");
        await Eval("aiFillLayout.closeOptions();");
        await Eval("document.getElementById('prompt').focus();");await Insert("NEW UNSENT TEXT");
        await Check("document.getElementById('prompt').value==='NEW UNSENT TEXT'&&trustedInputs.some(x=>x.id==='prompt'&&x.trusted)","WebView trusted input reaches actual editable prompt before native draft reply");
        await Task.Delay(350);
        Check(saves==1,"pending initialization does not overwrite host preferences before reply");
        Reply(initId,initValue);await Until("draftRestored===1");await Task.Delay(350);
        await Check("document.getElementById('prompt').value==='NEW UNSENT TEXT'","late production ui-init receipt retains newly typed text");
        await Check("document.getElementById('mode').value==='expand'&&document.getElementById('count').value==='4'&&document.getElementById('workflow').value==='remove-product'&&aiFillProductSkills.count('product-lighting')===3","untouched host preferences restore independently of prompt edit");
        var saved=Read();Check(Json.Str(saved,"prompt")=="NEW UNSENT TEXT"&&Json.Str(saved,"count")=="4"&&Json.Str(saved,"workflow")=="remove-product","actual host AtomicWrite receives merged draft after old debounce window");
        await Check("aiFillProductSkills.count('remove-product')===2","explicit default-two choice survives native quantity four");
        Check(Json.Str(Json.Object(Json.Encode(saved["productSkillCounts"])),"remove-product")=="2","actual native draft persists direct default-two choice");
        // A second navigation tests reopening the real file written above.
        initId=null;web.CoreWebView2.Reload();await Until("window.aiFillUpdateSnapshot&&!document.getElementById('generate').disabled");
        await Check("document.getElementById('prompt').value==='NEW UNSENT TEXT'&&aiFillProductSkills.count('remove-product')===2","local reopen retains the user text and explicit quantity before native reply");
        // CDP key events delete the actual editor selection, no synthetic input dispatch.
        await Eval("document.getElementById('prompt').focus();document.execCommand('selectAll');");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyDown\",\"key\":\"Backspace\",\"code\":\"Backspace\",\"windowsVirtualKeyCode\":8}");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyUp\",\"key\":\"Backspace\",\"code\":\"Backspace\",\"windowsVirtualKeyCode\":8}");
        await Check("document.getElementById('prompt').value===''","trusted Backspace clears the real prompt editor");
        string deletionEpoch=await Eval("trustedInputs.findLast(x=>x.id==='prompt').epoch");long replyEpoch=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Reply(initId,initValue);await Until("draftRestored===1");await Task.Delay(350);
        await Check("("+replyEpoch+"-trustedInputs.findLast(x=>x.id==='prompt').epoch)>=0&&("+replyEpoch+"-trustedInputs.findLast(x=>x.id==='prompt').epoch)<250","native receipt arrives before the pending 250ms save deadline");
        Console.WriteLine("INFO: trusted-delete-epoch="+deletionEpoch+"; native-reply-epoch="+replyEpoch);
        var cleared=Read();Check(Json.Str(cleared,"prompt")==""&&Json.Str(cleared,"count")=="4"&&Json.Str(cleared,"workflow")=="remove-product","reply before debounce deadline saves empty trusted edit with restored host preferences");
        Reply(initId,new{appearance="ios",theme="dark",taskbar=new{prompt="DUPLICATE OLD PROMPT",count="2",workflow=""}});await Task.Delay(350);
        await Check("document.getElementById('prompt').value===''","duplicate old receipt cannot revive explicitly deleted text");
        // Clear finishes reference persistence before the independent draft
        // reply. Its direct ui-taskbar save must not race initialized defaults.
        await Eval("localStorage.removeItem('ai-fill-taskbar-draft');");
        Save(new{prompt="OLD CLEAR DRAFT",count="4",countExplicit=true,mode="expand",promptMode="direct",workflow="product-lighting",productSkillCounts=new Dictionary<string,int>{{"remove-product",4},{"product-lighting",3},{"move-repair",1}}});
        initId=null;web.CoreWebView2.Reload();await Until("window.aiFillUpdateSnapshot&&!document.getElementById('generate').disabled");
        await Eval("aiFillLayout.setWorkflow('remove-product');document.getElementById('prompt').focus();");await Insert("CLEAR THIS NOW");
        int beforeClear=saves,beforeReferences=commands.FindAll(c=>c=="reference-draft").Count;
        await ClickQuantity("#draft-clear");await Task.Delay(350);
        await Check("clearClicks.some(x=>x.trusted)&&document.getElementById('prompt').value===''&&document.getElementById('workflow').value===''&&draftRestored===0","trusted clear immediately removes text and skill while native draft remains pending");
        Check(commands.FindAll(c=>c=="reference-draft").Count>beforeReferences&&saves==beforeClear&&Json.Str(Read(),"prompt")=="OLD CLEAR DRAFT","completed reference clear and elapsed debounce do not write default preferences before draft receipt");
        Reply(initId,initValue);await Until("draftRestored===1&&!document.getElementById('draft-clear').disabled");await Task.Delay(350);
        var afterClear=Read();Check(Json.Str(afterClear,"prompt")==""&&Json.Str(afterClear,"workflow")==""&&Json.Str(afterClear,"count")=="4"&&Json.Str(afterClear,"mode")=="expand"&&Json.Str(Json.Object(Json.Encode(afterClear["productSkillCounts"])),"product-lighting")=="3","clear direct save uses merged host preferences and never revives cleared workflow");
        initId=null;web.CoreWebView2.Reload();await Until("window.aiFillUpdateSnapshot&&!document.getElementById('generate').disabled");Reply(initId,initValue);await Until("draftRestored===1");
        await Check("document.getElementById('prompt').value===''&&document.getElementById('workflow').value===''&&document.getElementById('count').value==='4'&&document.getElementById('mode').value==='expand'&&aiFillProductSkills.count('product-lighting')===3","native draft reopen after early clear retains untouched preferences and empty prompt/workflow");
        await Eval("localStorage.removeItem('ai-fill-taskbar-draft');");File.Delete(file);
        initId=null;web.CoreWebView2.Reload();await Until("window.aiFillUpdateSnapshot&&!document.getElementById('generate').disabled");
        Check(!File.Exists(file)&&Json.Encode(initValue).Contains("\"taskbar\":{}"),"real host RestoreMoveRepairDraft returns empty object when no taskbar file exists");
        Reply(initId,initValue);await Until("draftRestored===1");
        await Eval("document.getElementById('prompt').focus();");await Insert("FIRST USE");await Task.Delay(350);
        Check(Json.Str(Read(),"prompt")=="FIRST USE","first-use empty draft releases readiness and saves subsequent trusted input");
        Check(!commands.Exists(c=>c=="generate"||c.Contains("capture")||c=="move-repair-begin"),"restore does not capture, analyze or submit a task");
        await Check("uiErrors.length===0","actual page remains free of JavaScript errors");
        File.WriteAllText(Path.Combine(output,"evidence.json"),Json.Encode(new{passes=passes,failures=failures,commands=commands,promptInputs=await Eval("JSON.stringify(trustedInputs)"),actualPhotoshopAcceptance=false}));
        Console.WriteLine("Checks: "+passes+" PASS / "+failures+" FAIL; real WebView trusted input and host draft persistence; not Photoshop acceptance.");
        if(failures>0)Environment.ExitCode=1;
    }
}
