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

// Production page and real host draft normalization/persistence. The other
// commands are local replies; Photoshop, account and generation are forbidden.
class ProductSkillDraftWebView : Form {
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    readonly string root,output,file;
    readonly FillBar host=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));
    Dictionary<string,object> generated;
    int checks,saves,init;bool slowReference,clearSavedBeforeReply;readonly List<string> commands=new List<string>();
    [STAThread] static void Main(string[] args){
        using(var log=new StreamWriter(args[2],false,System.Text.Encoding.UTF8){AutoFlush=true}){
            Console.SetOut(log);Console.SetError(log);Application.EnableVisualStyles();Application.Run(new ProductSkillDraftWebView(args[0],args[1]));
        }
    }
    ProductSkillDraftWebView(string source,string artifacts){
        root=Path.GetFullPath(source);output=Path.GetFullPath(artifacts);file=Path.Combine(output,"taskbar.json");
        StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ShowInTaskbar=false;ClientSize=new Size(640,640);Controls.Add(web);
        Load+=async delegate{try{await Run();}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}finally{Close();}};
    }
    object Call(string name,object value){return typeof(FillBar).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(host,new[]{value});}
    void Save(object draft){typeof(FillBar).GetMethod("AtomicWrite",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new[]{(object)file,Json.Encode(Call("MoveRepairDraft",draft))});saves++;}
    Dictionary<string,object> Read(){return File.Exists(file)?Json.Object(File.ReadAllText(file)):new Dictionary<string,object>();}
    async void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){
        var m=Json.Object(e.WebMessageAsJson);string cmd=Json.Str(m,"command"),id=Json.Str(m,"id");commands.Add(cmd);object value=true;bool ok=true;string error="";
        try{
            var data=m.ContainsKey("data")?m["data"] as Dictionary<string,object>:new Dictionary<string,object>();
            if(cmd=="init")value=new{settings=new{baseUrl="https://example.invalid/v1",imageModel="gemini-nano-banana-2.1",imageProtocol="gemini",resolution="auto",colorPreset="none"},models=ModelCatalog.Presets,panel=new{pinned=false},references=new object[0]};
            else if(cmd=="ui-init"){init++;value=new{appearance="ios",theme="dark",taskbar=Call("RestoreMoveRepairDraft",Read())};}
            else if(cmd=="ui-taskbar")Save(data);
            else if(cmd=="reference-draft" && slowReference){int before=saves;await Task.Delay(650);clearSavedBeforeReply=saves>before;}
            else if(cmd=="generate"){generated=data;value=new{cancelled=true};}
            else if(cmd=="update-state")value=new{currentVersion="test",state="unconfigured"};
            else if((cmd.Contains("move-repair")&&cmd!="move-repair-leave")||cmd.Contains("capture")||cmd.Contains("clipboard")||cmd=="settings")throw new Exception("Forbidden external action: "+cmd);
        }catch(Exception x){ok=false;error=x.ToString();}
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=id,ok=ok,value=value,error=error}));
    }
    async Task<string> Eval(string code){return await web.CoreWebView2.ExecuteScriptAsync(code);}
    async Task Reload(){
        var ready=new TaskCompletionSource<bool>();EventHandler<CoreWebView2NavigationCompletedEventArgs> done=null;
        done=(s,e)=>{web.CoreWebView2.NavigationCompleted-=done;ready.TrySetResult(e.IsSuccess);};
        web.CoreWebView2.NavigationCompleted+=done;web.CoreWebView2.Reload();
        if(!await ready.Task)throw new Exception("Local page reload failed");
        await Until("window.aiFillUpdateSnapshot&&!aiFillUpdateSnapshot().busy&&!document.getElementById('generate').disabled");
    }
    async Task Until(string code){for(int i=0;i<200;i++){if(await Eval("Boolean("+code+")")=="true")return;await Task.Delay(25);}throw new Exception("Timed out: "+code+"; errors="+await Eval("JSON.stringify(uiErrors)"));}
    void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);checks++;}
    async Task Check(string code,string label){Check(await Eval("Boolean("+code+")")=="true",label);}
    async Task Run(){
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(output,"profile"));await web.EnsureCoreWebView2Async(env);
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.uiErrors=[];addEventListener('error',e=>uiErrors.push(e.message));addEventListener('unhandledrejection',e=>uiErrors.push(String(e.reason)));");
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
        web.CoreWebView2.WebMessageReceived+=Message;web.Source=new Uri("https://ps-ai-canvas.local/index.html");
        await Until("window.aiFillUpdateSnapshot&&!aiFillUpdateSnapshot().busy&&!document.getElementById('generate').disabled");
        Check(init==1,"real page initialized once through local bridge");
        await Eval("aiFillProductSkills.setCount('remove-product',3);aiFillProductSkills.setCount('product-lighting',1);aiFillProductSkills.setCount('move-repair',4);const c=document.getElementById('count');c.value='4';c.dataset.countExplicit='true';document.getElementById('workflow').value='remove-product';document.getElementById('workflow').dispatchEvent(new Event('change',{bubbles:true}));");
        await Task.Delay(400);
        var counts=Read()["productSkillCounts"] as Dictionary<string,object>;
        Check(Convert.ToInt32(counts["remove-product"])==3&&Convert.ToInt32(counts["move-repair"])==4,"real page event persists all quantities through real host whitelist and atomic file");
        Save(Json.Object(await Eval("aiFillUpdateSnapshot()")));
        await Reload();
        await Check("aiFillProductSkills.count('remove-product')===3&&aiFillProductSkills.count('product-lighting')===1&&aiFillProductSkills.count('move-repair')===4","actual page reload and native ui-init restore independent quantities");
        await Check("document.getElementById('count').value==='4'&&document.getElementById('count').dataset.countExplicit==='true'","ordinary explicit count survives separately");
        slowReference=true;await Eval("document.getElementById('prompt').value='clear me';document.getElementById('draft-clear').click();");
        await Until("!aiFillUpdateSnapshot().busy&&document.getElementById('prompt').value===''");
        Check(clearSavedBeforeReply,"actual 250ms draft write precedes slow reference-draft reply");
        counts=Read()["productSkillCounts"] as Dictionary<string,object>;
        Check(Convert.ToInt32(counts["remove-product"])==3&&Json.Str(Read(),"workflow")=="","late direct clear save retains quantities and clears workflow");
        await Reload();
        await Check("aiFillProductSkills.count('remove-product')===3&&aiFillProductSkills.count('product-lighting')===1&&aiFillProductSkills.count('move-repair')===4&&document.getElementById('count').value==='4'","reopening actual native draft after clear retains all preferences");
        await Eval("document.getElementById('workflow').value='remove-product';document.getElementById('workflow').dispatchEvent(new Event('change',{bubbles:true}));document.getElementById('generate').click();");
        for(int i=0;i<100&&generated==null;i++)await Task.Delay(25);
        Check(generated!=null&&Json.Str(generated,"workflow")=="remove-product"&&Convert.ToInt32(generated["count"])==3&&Json.Bool(generated,"countExplicit"),"real Generate uses restored skill count without modifying ordinary saved count");
        await Check("document.getElementById('count').value==='4'&&uiErrors.length===0","page remains error-free with ordinary count unchanged");
        Check(!commands.Exists(c=>(c.Contains("move-repair")&&c!="move-repair-leave")||c.Contains("capture")||c=="settings"),"quantity restoration never captures a baseline, changes settings or invokes Photoshop");
        Console.WriteLine("Checks: "+checks+"; real WebView and host draft methods, mock generation boundary; not Photoshop acceptance.");
    }
}
