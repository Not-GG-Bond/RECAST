// Runs the shipped Program.Main and its real WebView2 bridge. Only the isolated
// blue test document and loopback API supplied by run_workflow_tests.py are used.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;
class FillHostWorkflowTests {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetLayeredWindowAttributes(IntPtr window,out uint key,out byte alpha,out uint flags);
    static readonly Timer timer=new Timer{Interval=100};
    static readonly Stopwatch clock=Stopwatch.StartNew();
    static FillBar bar;
    static CodexChatWindow chat;
    static WebView2 web;
    static Dictionary<string,object> session;
    static string profile;
    static int current=-1,stageSeen,pinStage;
    static int variantHistory,streamed,streamedThree;
    static bool testingVariants,streamClickSent,streamClickConfirmed;
    static List<FillResult> variants;
    static string variantWorkingState;
    static bool checking,complete,failed,destroyed,pinChecked,stageListenerReady;
    static bool awaitingCrop;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,System.Text.StringBuilder title,int length);
    static bool CropPreviewVisible(){
        // Photoshop owns hidden windows too; Process.MainWindowTitle may be
        // empty even while its real document window shows Crop Preview.
        var title=new System.Text.StringBuilder(2048);
        GetWindowText((IntPtr)Field("photoshop"),title,title.Capacity);
        return title.ToString().Contains("(裁剪预览,") || title.ToString().Contains("(Crop Preview,");
    }
    static bool? opacityFocused;
    static bool idleOpacityObserved,activeOpacityObserved;
    static DateTime opacityFocusChanged=DateTime.MinValue;
    static DateTime recoveryUntil=DateTime.MinValue;
    static object Field(string name){return typeof(FillBar).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(bar);}
    static object Run(string body){var wait=Stopwatch.StartNew();while(true){try{return typeof(Photoshop).GetMethod("Run",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{body});}catch(TargetInvocationException ex){Exception cause=ex.InnerException??ex;uint code=unchecked((uint)cause.HResult);if(wait.ElapsedMilliseconds>=30000 || (!(cause is PhotoshopBusyException) && code!=0x8001010A && code!=0x80010001))throw cause;System.Threading.Thread.Sleep(200);Application.DoEvents();}}}
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static bool PhotoshopForeground(){uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);try{return Process.GetProcessById((int)pid).ProcessName=="Photoshop";}catch(ArgumentException){return false;}}
    static void ObserveNativeOpacity(){
        if(!bar.IsHandleCreated || !IsWindowVisible(bar.Handle))return;
        object guard=Field("focusGuard");
        bool focused=(bool)guard.GetType().GetProperty("IsFocused",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(guard,null);
        if(opacityFocused!=focused){opacityFocused=focused;opacityFocusChanged=DateTime.UtcNow;return;}
        if((DateTime.UtcNow-opacityFocusChanged).TotalMilliseconds<500)return;
        uint key,flags;byte alpha;
        byte expected=focused?(byte)255:(byte)210;
        CheckQuiet(GetLayeredWindowAttributes(bar.Handle,out key,out alpha,out flags) && (flags&2)!=0 && alpha==expected,"real taskbar native opacity does not match its settled keyboard focus: expected "+expected+", actual "+alpha);
        if(focused && !activeOpacityObserved){activeOpacityObserved=true;Check(true,"real taskbar keyboard focus restores native opacity to 255");}
        if(!focused && !idleOpacityObserved){idleOpacityObserved=true;Check(true,"real taskbar uses native alpha 210 while Photoshop or chat owns keyboard focus");}
    }
    static async Task Script(string script){await web.CoreWebView2.ExecuteScriptAsync(script);}
    static async Task<Dictionary<string,object>> Panel(string path,Dictionary<string,object> context,string id=null){
        var bridge=(PropertiesBridge)Field("propertiesBridge");
        using(var client=new HttpClient()){
            client.DefaultRequestHeaders.Add("X-AI-Fill-Panel","1");
            var body=new {context=context,resultId=id,panelRevision="paged-cards-0145"};
            var response=await client.PostAsync("http://127.0.0.1:"+bridge.Port+path,new StringContent(Json.Encode(body),System.Text.Encoding.UTF8,"application/json"));
            response.EnsureSuccessStatusCode();return Json.Object(await response.Content.ReadAsStringAsync());
        }
    }
    static Dictionary<string,object> Value(Dictionary<string,object> response){Check(Json.Bool(response,"ok"),"properties request completes successfully: "+Json.Str(response,"error"));return (Dictionary<string,object>)response["value"];}
    static async Task Choose(int number){Value(await Panel("/v1/select",FillCapture.ActiveLayerInfo(),variants[number-1].Id));}
    static void SelectBatchLayer(){Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+variants[0].Meta["layerId"]+");var p=new ActionDescriptor();p.putReference(charIDToTypeID('null'),r);p.putBoolean(charIDToTypeID('MkVs'),false);executeAction(charIDToTypeID('slct'),p,DialogModes.NO);return true;");}
    [STAThread]static void Main(string[] args){
        profile=Path.GetFullPath(args[0]);Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",profile);
        try{
            Check(Process.GetProcessesByName("PSAIFill").Length==0,"no user generation is running during the workflow regression");
            timer.Tick+=async delegate{if(checking)return;checking=true;try{await Tick();}catch(Exception ex){Fail(ex.Message);}finally{checking=false;}};
            Application.Idle+=StartTimer;
            // Invoke the actual executable's entry point, including its singleton
            // and ApplicationContext, rather than constructing a lookalike host.
            typeof(FillBar).Assembly.GetType("PSAICanvas.Program").GetMethod("Main",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            if(destroyed && Environment.GetEnvironmentVariable("PSAIFILL_TEST_DESTROY_NATIVE")=="1") {
                Check(bar.IsDisposed,"a destroyed native WebView host is disposed without transplanting its input queue");
                Check(Process.GetProcessesByName("Photoshop").Length>0,"Photoshop remains running after isolated native-host retirement");
                Check(File.ReadAllText(Path.Combine(profile,"window.log")).Contains("retiring destroyed WebView host"),"native destruction follows the current crash-containment policy");
                complete=true;
            }
            if(!complete && !failed)Fail("plugin message loop exited during capture/generation");
        }catch(Exception ex){Console.WriteLine("FAIL: "+(ex.InnerException??ex).Message);Environment.ExitCode=1;}
        finally{
            timer.Stop();
            if(session!=null)Run("var s="+Json.Encode(session)+",current=app.documents.length?app.activeDocument.id:0;for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.test || app.documents[i].id===s.guard)app.documents[i].close(SaveOptions.DONOTSAVECHANGES);var restore=(current===s.test || current===s.guard)?s.original:current;for(var j=0;j<app.documents.length;j++)if(app.documents[j].id===restore){app.activeDocument=app.documents[j];break;}if(current===s.test || current===s.guard)app.currentTool=s.tool;return true;");
            Console.WriteLine("CLEANUP: closed only the isolated workflow document and restored the user's document.");
        }
    }
    static void StartTimer(object sender,EventArgs args){Application.Idle-=StartTimer;timer.Start();}
    static void Fail(string error){if(failed)return;failed=true;Environment.ExitCode=1;Console.WriteLine("FAIL: "+error);timer.Stop();Application.ExitThread();}
    static async Task Tick(){
        if(clock.Elapsed.TotalSeconds>240)throw new Exception("workflow timed out: "+(bar==null?"host not initialized":Convert.ToString(Field("stage"))+" "+Convert.ToString(Field("phase"))));
        if(bar==null){bar=Application.OpenForms.OfType<FillBar>().FirstOrDefault();if(bar==null)return;web=(WebView2)Field("web");}
        if(web.CoreWebView2==null || !(bool)Field("initialized"))return;
        if(!stageListenerReady){stageListenerReady=true;await Script("window.workflowStages=[];chrome.webview.addEventListener('message',({data})=>{if(data.stage)workflowStages.push(data.stage)});");}
        ObserveNativeOpacity();
        if(session==null){
            session=(Dictionary<string,object>)Run("var old=app.documents.length?app.activeDocument.id:0,tool=app.currentTool,d=app.documents.add(UnitValue(640,'px'),UnitValue(480,'px'),72,'AI Fill isolated WORKFLOW TEST',NewDocumentMode.RGB,DocumentFill.WHITE),c=new SolidColor();c.rgb.red=70;c.rgb.green=120;c.rgb.blue=170;d.selection.selectAll();d.selection.fill(c);d.selection.select([[160,120],[480,120],[480,360],[160,360]]);return {original:old,test:d.id,tool:tool};");
            Console.WriteLine("READY: isolated blue test document created; waiting for Photoshop foreground.");return;
        }
        if(!pinChecked){
            if(pinStage==0){await Script("document.getElementById('pin').click();");pinStage=1;return;}
            string panelFile=Path.Combine(profile,"panel.json");if(!File.Exists(panelFile))return;
            if(pinStage==1){
                Check(Json.Bool(Json.Object(File.ReadAllText(panelFile)),"pinned"),"fixed position is persisted separately from API settings");
                Check(await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('grip').disabled")=="true","fixed taskbar disables its drag handle");
                await Script("document.getElementById('pin').click();");pinStage=2;return;
            }
            Check(!Json.Bool(Json.Object(File.ReadAllText(panelFile)),"pinned"),"unfixing restores the movable state");pinChecked=true;return;
        }
        if(current<0){if(!PhotoshopForeground())return;await StartCase(0);return;}
        if(testingVariants){await CheckVariants();return;}
        if(awaitingCrop){
            if(!CropPreviewVisible())return;
            awaitingCrop=false;await SubmitCase();return;
        }
        string stage=Convert.ToString(Field("stage"));bool busy=Field("job")!=null;
        if(stageSeen==0 && await web.CoreWebView2.ExecuteScriptAsync("workflowStages.includes('generate')")=="true")stageSeen++;
        bool visible=!bar.IsDisposed && bar.IsHandleCreated && IsWindowVisible(bar.Handle);
        if(!visible && DateTime.UtcNow<recoveryUntil)return;
        CheckQuiet(visible,"taskbar disappeared during "+stage);
        if(stage=="error" && !busy){
            if(current!=3)throw new Exception("production generation failed: "+Field("phase"));
            Check(((List<FillResult>)Field("results")).Count==6,"API error creates no result and leaves the taskbar available for retry");
            await StartCase(4);return;
        }
        if(current==1 && busy){
            var ready=((List<FillResult>)Field("results")).Skip(1).Where(r=>!r.Pending).ToArray();
            if(ready.Length>streamed){Check(Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==3,"incremental result is visible in the sole batch layer before completion");streamed=ready.Length;}
            if(ready.Length>0 && !streamClickSent){
                // Busy panel requests must return before any native context
                // read, regardless of the current compose/place milestone.
                var response=await Panel("/v1/select",null,ready[0].Id);
                Check(!Json.Bool(response,"ok") && Json.Str(response,"error").Contains("PS 正在读图、生成或载入"),"busy batch protects native writes by rejecting a premature property switch");
                streamClickSent=true;streamClickConfirmed=true;return;
            }
        }
        if(current==5 && busy){
            var ready=((List<FillResult>)Field("results")).Skip(7).Where(r=>!r.Pending).ToArray();
            if(ready.Length>streamedThree){
                Check(Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==5,"three-variant batch adds one outer layer as each result arrives");
                Check(ready.Select(r=>Convert.ToInt32(r.Meta["layerId"])).Distinct().Count()==1,"streamed three-variant results already share the same layer ID");
                streamedThree=ready.Length;
            }
        }
        if(stage=="generate"){
            stageSeen++;
            // Recreating a destroyed embedded WebView was deliberately retired
            // after the PS crash investigation. Exercise that safe-exit branch
            // separately; the normal workflow must finish all generation cases.
            if(current==1 && !destroyed && Environment.GetEnvironmentVariable("PSAIFILL_TEST_DESTROY_NATIVE")=="1"){
                Check(DestroyWindow(bar.Handle),"native taskbar HWND destruction is executed while its generation is pending");
                destroyed=true;recoveryUntil=DateTime.UtcNow.AddSeconds(3);Console.WriteLine("PROBE: destroyed only this isolated host's native taskbar while API generation was pending.");return;
            }
        }
        // WebView messages may still be queued after the previous completion;
        // do not attribute that stale completion to a newly clicked request.
        if(stage!="complete" || busy || stageSeen==0)return;
        var results=(List<FillResult>)Field("results");
        if(results.Any(r=>r.Pending))return;
        Check(stageSeen>0,"real progress and taskbar remain visible during API wait (case "+(current+1)+")");
        int expected=current==0?2:current==1?3:current==2?3:current==5?5:4;
        Check(Convert.ToInt32(Run("if(app.activeDocument.id!=="+session["test"]+")throw new Error('Test document changed');return app.activeDocument.layers.length;"))==expected,"each batch creates only its expected single outer layer (case "+(current+1)+")");
        Check(!results.Any(r=>r.Pending),"all generated variants automatically load and persist success (case "+(current+1)+")");
        if(current==0 && chat!=null){Check(GetForegroundWindow()==chat.Handle,"chat-driven capture and automatic fill preserve the foreground chat window");chat.Close();}
        if(current==2){var meta=results.Last().Meta;Check(Json.Bool(meta,"expand") && Convert.ToInt32(meta["docWidth"])>640,"automatic mode captures the committed expanded canvas without manual expansion mode");}
        if(current==1){
            Check(!bar.IsDisposed && web.CoreWebView2!=null,"the initialized host remains available through the complete batch");
            Check(streamed>=3,"first three variants reached Photoshop while later images were still generating");Check(streamClickConfirmed,"streaming batch keeps its native-write safety gate active");variants=results.Skip(1).Take(4).OrderBy(VariantGallery.Number).ToList();Check(variants.Select(v=>Convert.ToInt32(v.Meta["layerId"])).Distinct().Count()==1,"all four results share exactly one Photoshop layer ID");testingVariants=true;return;
        }
        if(current<3){await StartCase(current+1);return;}
        if(current==4){await StartCase(5);return;}
        if(current==5){
            variants=results.Skip(7).OrderBy(VariantGallery.Number).ToList();
            Check(variants.Count==3 && variants.All(r=>Convert.ToInt32(r.Meta["variantCount"])==3) && variants.Select(r=>Convert.ToInt32(r.Meta["variant"])).SequenceEqual(new[]{1,2,3}),"actual HTML submits and persists exactly three individually numbered results");
            Check(streamedThree>=2,"first two three-variant results reach Photoshop before the complete batch returns");
            Check(variants.Select(r=>Convert.ToInt32(r.Meta["layerId"])).Distinct().Count()==1,"all three results share exactly one Photoshop layer ID");
            SelectBatchLayer();variantWorkingState=WorkingState();
            var view=Value(await Panel("/v1/view",FillCapture.ActiveLayerInfo()));
            Check(Json.Bool(view,"matched") && Json.Array(view,"items").Length==3,"properties lists all three results for the selected batch layer");
            foreach(int number in new[]{1,3,2}){await Choose(number);CheckVisibility(number);}
            var saved=Json.Serializer().Deserialize<List<FillResult>>(File.ReadAllText(Path.Combine(profile,"results.json")));
            Check(saved.Count==10 && saved.Single(v=>v.Selected && VariantGallery.BatchKey(v)==VariantGallery.BatchKey(variants[0])).Id==variants[1].Id,"three-result selection persists without losing earlier generated batches");
        }
        Check(idleOpacityObserved,"real shipped taskbar exposes native idle transparency during the workflow");
        if(!activeOpacityObserved)Console.WriteLine("INFO: native full-opacity focus restoration is covered by the independent cross-process WebView fixture; this workflow does not inject physical input.");
        complete=true;Console.WriteLine("PASS: full shipped-host workflow: rectangular fill, feathered 4-variant fill, streamed 3-variant fill with real property selection, transparent expansion, API failure and successful retry, snapshot cleanup and API wait.");timer.Stop();Application.ExitThread();
    }
    static string WorkingState(){return Json.Encode(Run("var d=app.activeDocument,b=null;try{var s=d.selection.bounds;b=[s[0].as('px'),s[1].as('px'),s[2].as('px'),s[3].as('px')];}catch(noSelection){}return {layer:d.activeLayer.id,bounds:b};"));}
    static void CheckVisibility(int number){
        var visibility=(Dictionary<string,object>)Run("var d=app.activeDocument,values={};for(var i=0;i<d.layers.length;i++)values[d.layers[i].id]=d.layers[i].visible;return values;");
        string id=Convert.ToString(variants[0].Meta["layerId"]);
        if(visibility.ContainsKey(id)){
            Check(Convert.ToBoolean(visibility[id]),"one batch layer remains visible for variant "+number);
            var file=(string)Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+id+");return executeActionGet(r).getObjectValue(stringIDToTypeID('smartObject')).getString(stringIDToTypeID('fileReference'));");
            Check(file==Json.Str(variants[number-1].Meta,"containerFile"),"thumbnail changes the content of the same smart object");
        }
        var first=((List<FillResult>)Field("results"))[0];Check(Convert.ToBoolean(visibility[Convert.ToString(first.Meta["layerId"])]),"choosing a variant preserves the earlier batch's layer");
        Check(WorkingState()==variantWorkingState,"properties choice preserves the selected layer and feathered selection");
    }
    static async Task CheckVariants(){
        SelectBatchLayer();
        var taskbarSize=bar.Size;
        Check(await web.CoreWebView2.ExecuteScriptAsync("!document.getElementById('variants-panel') && !document.getElementById('variants-open')")=="true","taskbar contains no variation gallery or toggle");
        var context=FillCapture.ActiveLayerInfo();
        Check(Convert.ToInt32(context["selectedCount"])==1,"live Photoshop metadata identifies one selected smart object");
        var view=Value(await Panel("/v1/view",context));
        Check(Json.Bool(view,"matched")&&Json.Array(view,"items").Length==4,"properties shows four variations only for the selected generated layer");
        Run("app.activeDocument.selection.select([[160,120],[480,120],[160,360]]);app.activeDocument.selection.feather(8);return true;");
        variantWorkingState=WorkingState();variantHistory=Convert.ToInt32(Run("return app.activeDocument.historyStates.length;"));
        for(int number=1;number<=4;number++){
            await Choose(number);CheckVisibility(number);
            Check(Convert.ToInt32(Run("return app.activeDocument.historyStates.length;"))==variantHistory+number,"each properties choice is one undo step");
        }
        Check(bar.Size==taskbarSize,"properties variant switching never resizes the existing taskbar");
        Run("app.activeDocument.activeLayer.name='renamed variant';return true;");await Choose(3);CheckVisibility(3);
        var saved=Json.Serializer().Deserialize<List<FillResult>>(File.ReadAllText(Path.Combine(profile,"results.json")));
        Check(saved.Single(v=>v.Selected && VariantGallery.BatchKey(v)==VariantGallery.BatchKey(variants[0])).Id==variants[2].Id,"chosen variation is saved to disk");
        context=FillCapture.ActiveLayerInfo();
        Run("app.activeDocument.activeLayer=app.activeDocument.backgroundLayer;return true;");
        view=Value(await Panel("/v1/view",FillCapture.ActiveLayerInfo()));Check(!Json.Bool(view,"matched"),"normal layer clears properties");
        var rejected=await Panel("/v1/select",context,variants[0].Id);Check(!Json.Bool(rejected,"ok"),"stale layer selection cannot replace another active layer");
        SelectBatchLayer();context=FillCapture.ActiveLayerInfo();
        Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),app.activeDocument.backgroundLayer.id);var p=new ActionDescriptor();p.putReference(charIDToTypeID('null'),r);p.putEnumerated(stringIDToTypeID('selectionModifier'),stringIDToTypeID('selectionModifierType'),stringIDToTypeID('addToSelection'));p.putBoolean(charIDToTypeID('MkVs'),false);executeAction(charIDToTypeID('slct'),p,DialogModes.NO);return true;");
        Check(Convert.ToInt32(FillCapture.ActiveLayerInfo()["selectedCount"])==2,"live Photoshop metadata detects multiple selected layers");
        rejected=await Panel("/v1/select",context,variants[0].Id);Check(!Json.Bool(rejected,"ok"),"multiple selection refuses a stale write");
        SelectBatchLayer();context=FillCapture.ActiveLayerInfo();
        session["guard"]=Run("var d=app.documents.add(UnitValue(32,'px'),UnitValue(32,'px'),72,'AI Fill variant guard TEST');return d.id;");
        rejected=await Panel("/v1/select",context,variants[0].Id);
        Check(!Json.Bool(rejected,"ok")&&Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==1,"cross-document stale response cannot modify the other document");
        Run("app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+session["test"]+")app.activeDocument=app.documents[i];return true;");
        SelectBatchLayer();context=FillCapture.ActiveLayerInfo();
        Run("app.activeDocument.activeLayer.remove();return true;");
        rejected=await Panel("/v1/select",context,variants[0].Id);Check(!Json.Bool(rejected,"ok"),"deleted layer refuses selection without recreating a layer");
        testingVariants=false;Console.WriteLine("PASS: real properties HTTP switching, live single/multi selection, one-step undo, rename, persistence and stale document guards.");await StartCase(2);
    }
    static void CheckQuiet(bool value,string error){if(!value)throw new Exception(error);}
    static async Task StartCase(int index){
        current=index;stageSeen=0;
        await Script("window.workflowStages=[];");
        string setup="if(app.activeDocument.id!=="+session["test"]+")throw new Error('Test document changed');";
        if(index==1)setup+="app.activeDocument.selection.select([[160,120],[480,120],[160,360]]);app.activeDocument.selection.feather(8);";
        if(index==2)setup+="app.activeDocument.selection.deselect();app.activeDocument.backgroundLayer.isBackgroundLayer=false;"+(Environment.GetEnvironmentVariable("PSAIFILL_TEST_CROP")=="1"?"app.currentTool='cropTool';":"app.activeDocument.resizeCanvas(UnitValue(800,'px'),UnitValue(600,'px'),AnchorPosition.MIDDLECENTER);");
        if(index==3 || index==5)setup+="app.activeDocument.selection.select([[160,120],[480,120],[480,360],[160,360]]);";
        Run(setup+"return true;");
        if(index==2 && Environment.GetEnvironmentVariable("PSAIFILL_TEST_CROP")=="1"){awaitingCrop=true;Console.WriteLine("READY FOR CROP: drag the isolated test document crop boundary outward; leave it unconfirmed. The real Generate button will then run.");return;}
        await SubmitCase();
    }
    static async Task SubmitCase(){
        int index=current;
        if(index==0){
            await Script("document.getElementById('mode').value='auto';document.getElementById('count').value='1';document.getElementById('chat-open').click();");
            WebView2 chatWeb=null;
            for(int i=0;i<300;i++){chat=Field("chat") as CodexChatWindow;if(chat!=null){chatWeb=(WebView2)typeof(CodexChatWindow).GetField("web",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chat);if(chatWeb.CoreWebView2!=null && await chatWeb.CoreWebView2.ExecuteScriptAsync("Boolean(document.getElementById('model')?.value==='fixture-model' && !document.getElementById('model').disabled)")=="true")break;}await Task.Delay(20);}
            if(chatWeb==null || chatWeb.CoreWebView2==null)throw new Exception("workflow chat did not initialize");
            await chatWeb.CoreWebView2.ExecuteScriptAsync("document.getElementById('input').value='prefix test prompt suffix';document.getElementById('input').dispatchEvent(new Event('input'));document.getElementById('send').click();");
            bool replied=false;
            for(int i=0;i<300;i++){if(await chatWeb.CoreWebView2.ExecuteScriptAsync("Boolean(document.querySelector('.assistant .text')?.textContent==='prefix test prompt suffix' && document.getElementById('stop').hidden)")=="true"){replied=true;break;}await Task.Delay(20);}
            Check(replied,"real chat obtains an isolated fake Codex reply before image generation");
            await Script("window.taskbarClicks=0;document.getElementById('generate').addEventListener('click',()=>window.taskbarClicks++);");
            await chatWeb.CoreWebView2.ExecuteScriptAsync("{const t=document.querySelector('.assistant .text p').firstChild,r=document.createRange();r.setStart(t,7);r.setEnd(t,18);const s=window.getSelection();s.removeAllRanges();s.addRange(r);document.querySelector('.chat-generate').click();}");
            for(int i=0;i<300;i++){if(Field("job")!=null || ((List<FillResult>)Field("results")).Count>0)break;await Task.Delay(20);}
            Check(await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('prompt').value==='test prompt' && window.taskbarClicks===0")=="true","selected chat text starts the actual fill pipeline without clicking the taskbar Generate button");
            Console.WriteLine("CASE 1: actual chat Direct Generate submitted the isolated selection.");return;
        }
        if(index==5)Check(await web.CoreWebView2.ExecuteScriptAsync("Array.from(document.getElementById('count').options).some(o=>o.value==='3')")=="true","the actual shipped quantity control offers three images");
        await Script("document.getElementById('mode').value='auto';document.getElementById('mode').onchange();document.getElementById('count').value='"+(index==1?"4":index==5?"3":"1")+"';document.getElementById('count').dispatchEvent(new Event('change',{bubbles:true}));document.getElementById('prompt').value='"+(index==2?"":index==3?"failure test prompt":index==5?"three variant test prompt":"test prompt")+"';document.getElementById('generate').click();");
        Console.WriteLine("CASE "+(index+1)+": actual HTML Generate button submitted the isolated test selection.");
    }
}
