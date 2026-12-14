using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;
class WebViewPatchTests : Form {
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    readonly Timer timeout=new Timer{Interval=60000};
    readonly string root;
    readonly string cases;
    readonly string fixture;
    bool done;
    protected override bool ShowWithoutActivation {get{return true;}}
    [STAThread]static void Main(string[] args){if(args.Length>3){var log=new StreamWriter(args[3],false);log.AutoFlush=true;Console.SetOut(log);}Application.EnableVisualStyles();Application.Run(new WebViewPatchTests(args[0],args.Length>1?args[1]:"patch-compose-cases.js",args.Length>2?args[2]:null));}
    WebViewPatchTests(string path,string cases,string fixture){this.cases=cases;this.fixture=fixture;
        root=Path.GetFullPath(path);StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ClientSize=new Size(820,300);ShowInTaskbar=false;
        Controls.Add(web);timeout.Tick+=delegate{Finish("Patch composition timed out");};
        Load+=async delegate{try{
            Console.WriteLine("INFO: creating WebView environment");
            var env=await CoreWebView2Environment.CreateAsync(null,fixture==null?Path.Combine(root,"test-results","webview-patch-profile"):Path.Combine(Path.GetDirectoryName(fixture),"udf"));
            await web.EnsureCoreWebView2Async(env);
            Console.WriteLine("INFO: WebView ready "+env.BrowserVersionString);
            web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
            web.CoreWebView2.WebMessageReceived+=Message;
            web.CoreWebView2.NavigationStarting+=delegate(object s,CoreWebView2NavigationStartingEventArgs n){Console.WriteLine("INFO: navigating "+n.Uri);};
            web.CoreWebView2.NavigationCompleted+=async delegate(object s,CoreWebView2NavigationCompletedEventArgs n){try{
                Console.WriteLine("INFO: navigation completed "+n.IsSuccess+" "+n.WebErrorStatus);
                var nativePlans=new List<object>();
                foreach(var dims in new[]{new[]{2752,1536},new[]{688,384},new[]{448,600},new[]{1376,768}}){
                    var settings=new Dictionary<string,object>{{"imageProtocol","gemini"},{"imageModel",ModelCatalog.DefaultModel},{"geminiExtra","{}"}};
                    nativePlans.Add(GenerationPlan.Create(settings,dims[0],dims[1]));
                }
                await web.CoreWebView2.ExecuteScriptAsync("window.nativeGeometryPlans="+Json.Encode(nativePlans)+";");
                var selectionPlan=GenerationPlan.Create(new Dictionary<string,object>{{"imageProtocol","gemini"},{"imageModel",ModelCatalog.DefaultModel},{"geminiExtra","{}"}},240,140);
                selectionPlan.ConfigureCapturedSelection(new Dictionary<string,object>{{"selection",true},{"global",false},{"autoExpand",false}});
                await web.CoreWebView2.ExecuteScriptAsync("window.nativeCapturedSelectionPlan="+Json.Encode(selectionPlan)+";");
                using(var mask=new Bitmap(480,320,System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
                    using(var g=Graphics.FromImage(mask)){g.Clear(Color.Transparent);g.FillRectangle(Brushes.White,64,40,352,240);}
                    for(int y=40;y<280;y++)mask.SetPixel(64,y,Color.FromArgb(128,255,255,255));
                    mask.SetPixel(220,160,Color.FromArgb(128,255,255,255));
                    PsdSelectionMask.OpenOutpaintOverlap(mask,.15);
                    using(var png=new MemoryStream()){mask.Save(png,System.Drawing.Imaging.ImageFormat.Png);await web.CoreWebView2.ExecuteScriptAsync("window.capturedOutpaintMask="+Json.Encode(ApiClient.DataUrl(png.ToArray()))+";");}
                }
                string realEdge=Path.Combine(root,"test-results","0386-edge-fill","source.png");
                if(File.Exists(realEdge))await web.CoreWebView2.ExecuteScriptAsync("window.solidEdgeScreenshot="+Json.Encode(ApiClient.DataUrl(File.ReadAllBytes(realEdge)))+";");
                if(fixture!=null)await web.CoreWebView2.ExecuteScriptAsync("window.moveMaskFixtures="+File.ReadAllText(fixture)+";");
                string testScript=File.ReadAllText(Path.Combine(root,"tests",cases));
                Console.WriteLine("INFO: injecting "+cases+" "+testScript.Length);
                Console.WriteLine("INFO: injection result "+await web.CoreWebView2.ExecuteScriptAsync(testScript));
            }catch(Exception e){Finish(e.ToString());}};
            web.Source=new Uri("https://ps-ai-canvas.local/index.html");timeout.Start();
        }catch(Exception e){Finish(e.ToString());}};
    }
    void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){try{
        var message=Json.Object(e.WebMessageAsJson);string command=Json.Str(message,"command");
        if(command=="test-phase"){Console.WriteLine("INFO: "+Json.Str(message,"text"));return;}
        if(command=="normalize-trace"){var d=message["data"] as Dictionary<string,object>;Console.WriteLine("TRACE: "+Json.Str(d,"normalizeId")+" "+Json.Str(d,"phase"));return;}
        if(command=="test-compose"){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(message["data"]));return;}
        if(command=="test-save"){
            string folder=Path.Combine(root,"test-results","patch-compose");Directory.CreateDirectory(folder);
            string name=Json.Str(message,"name");if(name!=Path.GetFileName(name))throw new Exception("Invalid fixture filename");
            string image=Json.Str(message,"image");File.WriteAllBytes(Path.Combine(folder,name),Convert.FromBase64String(image.Substring(image.IndexOf(',')+1)));return;
        }
        if(command=="test-save-json"){
            string folder=Path.Combine(root,"test-results","patch-compose");Directory.CreateDirectory(folder);
            string name=Json.Str(message,"name");if(name!=Path.GetFileName(name) || !name.EndsWith(".json",StringComparison.Ordinal))throw new Exception("Invalid fixture metadata filename");
            File.WriteAllText(Path.Combine(folder,name),Json.Encode(message["value"]));return;
        }
        if(command=="test-pass"){Console.WriteLine("PASS: "+Json.Str(message,"text"));return;}
        if(command=="test-error"){Finish(Json.Str(message,"error"));return;}
        if(command=="test-complete"){Finish(null);return;}
        object value=true;
        if(command=="init")value=new{settings=new{baseUrl="http://127.0.0.1:1/v1",imageModel="image-test",imageProtocol="openai"},apiKey="",models=ModelCatalog.Presets};
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(message,"id"),ok=true,value=value}));
        if(command=="normalized")web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{testNormalized=message["data"]}));
    }catch(Exception ex){Finish(ex.ToString());}}
    void Finish(string error){if(done)return;done=true;timeout.Stop();if(error!=null){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}Close();}
}
