using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using PSAICanvas;

class NativePropertiesCandidate {
    static NativePropertiesWindow window;
    static string output,image;
    static int total=16,selected=1,layer=3,calls,writes,contextCalls;
    static bool busy,fail,delayed;
    static TaskCompletionSource<bool> delay;
    static Dictionary<string,object> Context(){return new Dictionary<string,object>{{"docId",83},{"layerId",layer},{"selectedCount",1},{"fileReference","fixture.psd"},{"compID",selected}};}
    static object View(Dictionary<string,object> context) {
        return new {matched=total>0,context=context,batchId="fixture-"+layer,layerName="隔离样例 · 生成方案",total=total,canSelect=!busy,items=Enumerable.Range(1,total).Select(n=>new{id="r"+n,number=n,label="方案 "+n,selected=n==selected,thumbnail=image,pending=false,unavailable=false}).ToArray()};
    }
    static async Task<object> Dispatch(string path,Dictionary<string,object> data) {
        calls++;
        if(path=="/v1/context"){contextCalls++;return total==0?null:Context();}
        if(path=="/v1/preview")return new{image=image,width=640,height=480};
        if(path=="/v1/select") {
            if(fail)throw new Exception("隔离模拟：PS繁忙");
            var bound=(Dictionary<string,object>)data["context"];
            if(Json.Str(bound,"layerId")!=layer.ToString())throw new Exception("图层已改变");
            selected=int.Parse(Json.Str(data,"resultId").Substring(1));writes++;return View(Context());
        }
        var snapshot=View(Context());
        if(delayed){delayed=false;await delay.Task;}
        return snapshot;
    }
    static Task<object> Health(){return Task.FromResult<object>(new{ok=true,uiAppearance="ios",uiTheme=theme,activity=new{placing=busy}});}
    static string theme="dark";
    [STAThread]static void Main(string[] args) {
        Application.EnableVisualStyles();string root=args.Length>0?args[0]:AppDomain.CurrentDomain.BaseDirectory;output=args.Length>1?args[1]:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AI-Fill-NativePropertiesCandidate","logs");Directory.CreateDirectory(output);
        bool test=args.Contains("--test"),live=args.Contains("--live");
        using(var log=new StreamWriter(Path.Combine(output,"native.log"),false,new System.Text.UTF8Encoding(false))) {
            log.AutoFlush=true;if(test)Console.SetOut(log);
            using(var bmp=new Bitmap(640,480)){using(var g=Graphics.FromImage(bmp)){g.Clear(Color.FromArgb(77,116,137));g.FillEllipse(Brushes.Coral,120,60,350,350);g.DrawString("AI Fill - isolated fixture",new Font("Segoe UI",20),Brushes.White,40,425);}using(var ms=new MemoryStream()){bmp.Save(ms,ImageFormat.Png);image="data:image/png;base64,"+Convert.ToBase64String(ms.ToArray());}}
            NativePropertiesConnection connection=live?new NativePropertiesConnection():null;
            window=new NativePropertiesWindow(Path.Combine(root,"uxp"),Path.Combine(Path.GetTempPath(),"aifill-native-properties-candidate",Guid.NewGuid().ToString("N")),live?(Func<string,Dictionary<string,object>,Task<object>>)connection.Request:Dispatch,live?(Func<Task<object>>)connection.Health:Health);
            if(test)window.Text+=" · 隔离候选";
            window.InitializationFailed+=error=>{Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;window.Close();};
            if(test)window.Shown+=async delegate{bool failed=false;try{await Run();}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;failed=true;}if(failed)try{await Capture("failure");}catch{}window.Close();};
            Application.Run(window);if(connection!=null)connection.Dispose();
        }
    }
    static async Task<string> Eval(string code){return await window.CandidateWebView.CoreWebView2.ExecuteScriptAsync(code);}
    static async Task Until(string expression){for(int i=0;i<200;i++){if(window.Ready && await Eval("Boolean("+expression+")")=="true")return;await Task.Delay(25);}throw new Exception("Timeout: "+expression);}
    static void Check(bool value,string title){if(!value)throw new Exception(title);Console.WriteLine("PASS: "+title);}
    static async Task Assert(string expression,string title){Check(await Eval("Boolean("+expression+")")=="true",title);}
    static async Task Capture(string name){using(var file=File.Create(Path.Combine(output,name+".png")))await window.CandidateWebView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);}
    static async Task Refresh(){await Eval("window.testRefreshDone=false;controller.refresh().finally(()=>{window.testRefreshDone=true});true");await Until("window.testRefreshDone");}
    static async Task Run() {
        await Until("!document.getElementById('properties').hidden && document.getElementById('count').textContent==='1/16'");
        Check(window.Text.Contains("候选"),"Native window is explicitly an isolated candidate");
        await Assert("cards.length===4 && !document.querySelector('#variant-pages').hidden","Actual four persistent cards and pagination reused");
        foreach(string color in new[]{"dark","light"}) {
            theme=color;await Eval("syncAppearance()");await Until("document.body.className.includes('theme-"+color+"')");
            window.ClientSize=new Size(360,720);await Capture("native-360x720-"+color);
            window.ClientSize=new Size(320,480);await Capture("native-320x480-"+color);
            await Assert("document.documentElement.scrollWidth<=innerWidth","Narrow window has no horizontal overflow ("+color+")");
        }
        window.ClientSize=new Size(360,720);
        await Eval("document.getElementById('variants-next').click()");await Until("document.getElementById('variant-number-1').textContent==='5'");
        await Eval("document.getElementById('variant-1').click()");await Until("document.getElementById('count').textContent==='5/16'");Check(selected==5 && writes==1,"Page two selects fifth result through same bound dispatch");
        await Eval("document.getElementById('variants-next').click();document.getElementById('variants-next').click();document.getElementById('variant-4').click()");await Until("document.getElementById('count').textContent==='16/16'");Check(selected==16 && writes==2,"Last page selects result sixteen");
        await Capture("native-page-four");
        await Eval("document.getElementById('preview-open').dispatchEvent(new MouseEvent('dblclick'))");await Until("!document.getElementById('full-image').hidden");await Capture("native-full-preview");
        await Eval("document.getElementById('full-preview').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");await Assert("document.getElementById('full-preview').hidden","Escape closes full preview");
        busy=true;await Refresh();await Assert("document.getElementById('variant-4').getAttribute('aria-disabled')==='true' && !document.getElementById('properties').hidden","Short write lock keeps existing results visible, disables selection");
        busy=false;await Refresh();await Assert("document.getElementById('variant-4').getAttribute('aria-disabled')==='false'","Write lock automatically recovers");
        fail=true;await Eval("controller.select('r15')");await Until("document.getElementById('status').textContent.includes('PS繁忙')");await Assert("document.getElementById('status').textContent.includes('PS繁忙')","Failed selection is visible and remains retryable");fail=false;
        await Eval("controller.select('r15')");await Until("document.getElementById('count').textContent==='15/16'");
        delayed=true;delay=new TaskCompletionSource<bool>();await Eval("window.oldRefresh=controller.refresh();true");await Task.Delay(60);layer=9;selected=1;await Refresh();delay.SetResult(true);await Task.Delay(80);await Assert("controller.view.context.layerId===9","Late old-layer response cannot restore stale view");
        total=1;await Refresh();await Assert("document.getElementById('variant-pages').hidden && document.getElementById('count').textContent==='1/1'","Legacy single result uses same renderer without pagination");await Capture("native-single");
        total=0;await Refresh();await Assert("!document.getElementById('empty').hidden && document.getElementById('properties').hidden","Empty state uses actual renderer");await Capture("native-empty");
        await Task.Delay(100);int emptyReads=contextCalls;await Task.Delay(3900);Check(contextCalls-emptyReads<=2,"Visible empty window uses bounded slower context polling");
        window.Hide();await Task.Delay(100);int hiddenCalls=calls;await Task.Delay(3900);Check(calls==hiddenCalls,"Hidden window stops all polling");window.Show();await Until("visible");
        await Assert("typeof require==='undefined' && !!aiFillPropertiesPlatform && typeof AIFillPropertiesController==='function'","Browser path runs without Adobe require/registration");
        await Assert("!document.querySelector('script[src*=\"canvas-material\"]')","No new glass/canvas dependency silently enabled");
        string before=window.CandidateWebView.Source.ToString();window.CandidateWebView.Source=new Uri("https://example.invalid/");await Task.Delay(120);await Assert("location.href==='https://aifill-properties.local/native.html' && !!document.getElementById('properties')","External navigation rejected; actual document and renderer remain local");
        Check(writes==3,"No polling/preview retry generates additional selection writes");
    }
}
