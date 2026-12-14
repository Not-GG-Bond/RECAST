// Real frozen host capture -> packaged WebView Canvas -> shared PSD -> PS pixels.
// Only targets the two exact MCP-owned document identities supplied by the runner.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class ReturnPixelChainLive : Form {
    readonly WebView2 web = new WebView2 { Dock = DockStyle.Fill };
    readonly Dictionary<string,object> input, a, b, report = new Dictionary<string,object>();
    readonly string folder, release;
    TaskCompletionSource<Dictionary<string,object>> pending;
    bool started;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var p=base.CreateParams;p.ExStyle|=0x08000080;return p; } }
    static object Ps(string code) { try { return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code}); } catch(TargetInvocationException e) { throw e.InnerException??e; } }
    string Target(Dictionary<string,object> target) { return "var d=null;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+target["document_id"]+" && app.documents[i].name==="+Json.Encode(target["expected_name"])+")d=app.documents[i];if(!d)throw Error('Owned test document missing');"; }
    object At(Dictionary<string,object> target,string body) { return Ps(Target(target)+"app.activeDocument=d;"+body); }
    string Working() { return Json.Encode(Ps(Target(b)+"if(app.activeDocument.id!==d.id)throw Error('B was not restored');var r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));return {id:d.id,layer:d.activeLayer.id,history:executeActionGet(r).getInteger(stringIDToTypeID('ID')),saved:d.saved,layers:d.layers.length};")); }
    void Save(string name,string data,bool finalPatch=false) { var bytes=Convert.FromBase64String(data.Substring(data.IndexOf(',')+1));File.WriteAllBytes(Path.Combine(folder,name),finalPatch?PngColorProfile.AsSrgb(bytes):bytes); }
    string Data(string name) { return ApiClient.DataUrl(File.ReadAllBytes(Path.Combine(folder,name))); }
    void Export(string name) { At(a,"var f=new File("+Json.Encode(Path.Combine(folder,name))+");if(f.exists)throw Error('No overwrite');d.saveAs(f,new PNGSaveOptions(),true,Extension.LOWERCASE);return true;"); }
    void Check(bool valid,string message) { if(!valid)throw new Exception(message);Console.WriteLine("PASS: "+message); }
    ReturnPixelChainLive(string inputs,string app) {
        input=Json.Object(File.ReadAllText(inputs));a=(Dictionary<string,object>)input["a"];b=(Dictionary<string,object>)input["b"];
        folder=Json.Str(input,"folder");release=app;
        StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ClientSize=new Size(820,300);ShowInTaskbar=false;Controls.Add(web);
        Load+=async delegate { try {
            var runtime=Path.Combine(release,"WebView2Runtime");
            var env=await CoreWebView2Environment.CreateAsync(Directory.Exists(runtime)?runtime:null,Path.Combine(folder,"udf"));
            await web.EnsureCoreWebView2Async(env);
            web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(release,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
            web.CoreWebView2.WebMessageReceived+=(s,e)=>{
                var m=Json.Object(e.WebMessageAsJson);string cmd=Json.Str(m,"command");
                if(cmd=="normalized" && pending!=null)pending.TrySetResult((Dictionary<string,object>)m["data"]);
                web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(m,"id"),ok=true,value=cmd=="init"?(object)new{settings=new{imageModel=ModelCatalog.DefaultModel,imageProtocol="gemini",baseUrl="http://127.0.0.1:1"},apiKey="",models=ModelCatalog.Presets}:true}));
            };
            web.CoreWebView2.NavigationCompleted+=async delegate(object sender,CoreWebView2NavigationCompletedEventArgs e) {
                if(started || !e.IsSuccess)return;started=true;
                try { await Run(); } catch(Exception error) { report["error"]=error.ToString();Console.WriteLine("FAIL: "+error);Environment.ExitCode=1; }
                finally { File.WriteAllText(Path.Combine(folder,"production-report.json"),Json.Encode(report));Close(); }
            };
            web.Source=new Uri("https://ps-ai-canvas.local/index.html");
        } catch(Exception e) { report["error"]=e.ToString();File.WriteAllText(Path.Combine(folder,"production-report.json"),Json.Encode(report));Environment.ExitCode=1;Close(); } };
    }
    async Task<Dictionary<string,object>> Process(string operation,string image,string mask,GenerationPlan plan,string reference) {
        pending=new TaskCompletionSource<Dictionary<string,object>>();
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{operation=operation,normalizeId=Guid.NewGuid().ToString("N"),images=new[]{image},mask=mask,reference=reference,plan=plan,width=plan.width,height=plan.height,autoExpand=false,fullImage=false,smartOutpaint=false}));
        if(await Task.WhenAny(pending.Task,Task.Delay(30000))!=pending.Task)throw new Exception("Actual packaged Canvas timed out; no retry");
        var value=await pending.Task;if(Json.Str(value,"error").Length>0)throw new Exception(Json.Str(value,"error"));return value;
    }
    async Task Run() {
        report["assembly"]=typeof(FillCapture).Assembly.Location;report["version"]=BuildInfo.Version;
        string profile=Json.Str(input,"profile","srgb");
        Check(profile=="srgb" || profile=="adobe-rgb" || profile=="untagged","known target profile fixture");
        At(a,@"if(d.width.as('px')!==512 || d.height.as('px')!==384)throw Error('Fixture geometry');
d.convertProfile('sRGB IEC61966-2.1',Intent.RELATIVECOLORIMETRIC,true,true);
var c=new SolidColor();for(var y=0;y<6;y++)for(var x=0;x<8;x++){
c.rgb.red=35+(x*29+y*17)%180;c.rgb.green=40+(x*13+y*31)%170;c.rgb.blue=45+(x*37+y*23)%160;
d.selection.select([[x*64,y*64],[(x+1)*64,y*64],[(x+1)*64,(y+1)*64],[x*64,(y+1)*64]],SelectionType.REPLACE,0,false);d.selection.fill(c);
}d.selection.deselect();return true;");
        if(profile=="adobe-rgb")At(a,"d.convertProfile('Adobe RGB (1998)',Intent.RELATIVECOLORIMETRIC,true,true);return true;");
        if(profile=="untagged")At(a,"d.colorProfileType=ColorProfile.WORKING;return true;");
        var targetProfile=(Dictionary<string,object>)At(a,"return {name:d.colorProfileName,type:String(d.colorProfileType)};");
        if(profile=="untagged")At(a,"d.colorProfileType=ColorProfile.NONE;return true;");
        report["profile"]=profile;report["effectiveProfile"]=targetProfile;
        report["profileAtCapture"]=At(a,"return {name:d.colorProfileType===ColorProfile.NONE?null:d.colorProfileName,type:String(d.colorProfileType)};");
        Export("before.png");
        string selection=Json.Str(input,"selection","rectangle");report["selection"]=selection;
        Check(selection=="rectangle" || selection=="stepped-hole","known authored selection fixture");
        if(selection=="stepped-hole")At(a,@"d.selection.select([[143,107],[292,107],[292,154],[254,154],[254,244],[143,244]],SelectionType.REPLACE,0,false);
d.selection.select([[174,136],[207,136],[207,168],[174,168]],SelectionType.DIMINISH,0,false);return true;");
        else At(a,"d.selection.select([[143,107],[292,107],[292,244],[143,244]],SelectionType.REPLACE,0,false);return true;");
        Directory.CreateDirectory(Path.Combine(folder,"capture"));
        var captured=FillCapture.CaptureForGeneration(Path.Combine(folder,"capture"),"auto","");
        var meta=(Dictionary<string,object>)captured["meta"];
        File.WriteAllText(Path.Combine(folder,"capture-meta.json"),Json.Encode(meta));
        Save("captured.png",Json.Str(captured,"image"));Save("captured-mask.png",Json.Str(captured,"mask"));
        Check(Convert.ToInt32(meta["docId"])==Convert.ToInt32(a["document_id"]),"capture is bound to exact owned A");
        report["selectionAfterCapture"]=At(a,"try{d.selection.bounds;return true;}catch(noSelection){return false;}");
        Check(!Convert.ToBoolean(report["selectionAfterCapture"]),"selection released after successful capture");
        var settings=new Dictionary<string,object>{{"generationChannel","api"},{"imageProtocol","gemini"},{"imageModel",ModelCatalog.DefaultModel},{"geminiExtra","{}"},{"resolution","default"}};
        var plan=GenerationPlan.Create(settings,Convert.ToInt32(meta["pixelWidth"]),Convert.ToInt32(meta["pixelHeight"]));
        plan.ConfigureCapturedSelection(meta);plan.selectionFeatherFraction=0;plan.applyUserPreset=false;plan.ConfigureColorIntent("");
        File.WriteAllText(Path.Combine(folder,"plan.json"),Json.Encode(plan));
        var prepared=await Process("prepare",Json.Str(captured,"image"),Json.Str(captured,"mask"),plan,null);
        Save("prepared.png",(string)Json.Array(prepared,"images")[0]);
        string mask=Json.Str(prepared,"mask");if(mask.Length==0)mask=Json.Str(captured,"mask");Save("return-mask.png",mask);
        At(b,"return true;");string working=Working();
        var noop=await Process("compose",Data("prepared.png"),mask,plan,Json.Str(captured,"image"));
        Save("noop-patch.png",(string)Json.Array(noop,"images")[0],true);
        meta["batchId"]="pixel-chain-"+Guid.NewGuid().ToString("N");meta["variant"]=1;meta["variantCount"]=2;BatchLayer.SetCanvas(meta,Path.Combine(folder,"noop-patch.png"));
        int layer=BatchLayer.Apply(Path.Combine(folder,"noop-patch.png"),meta,0,new[]{Json.Str(meta,"containerFile")},true);
        report["firstLayerId"]=layer;
        Check(working==Working(),"no-op shared-PSD return restores B document/layer/history");
        Export("noop-composite.png");
        using(var raw=new Bitmap(Path.Combine(folder,"prepared.png"))) {
            using(var g=Graphics.FromImage(raw))g.Clear(Color.FromArgb(255,230,40,70));
            raw.SetResolution(72,72);raw.Save(Path.Combine(folder,"changed-raw.png"),ImageFormat.Png);
        }
        // Deliberately unrelated RGB disables registration rather than inventing
        // a correspondence, while the authored hard mask remains authoritative.
        var changed=await Process("compose",Data("changed-raw.png"),mask,plan,Json.Str(captured,"image"));
        Save("changed-patch.png",(string)Json.Array(changed,"images")[0],true);
        // Independent Photoshop color-conversion reference. This opens only
        // our newly generated tagged patch, never a user's document or profile.
        string expectedProfile=Json.Str(targetProfile,"name");
        report["expectedConversion"]=Ps("var previous=app.activeDocument,copy=null;try{copy=app.open(new File("+Json.Encode(Path.Combine(folder,"changed-patch.png"))+"));copy.convertProfile("+Json.Encode(expectedProfile)+",Intent.RELATIVECOLORIMETRIC,true,true);copy.saveAs(new File("+Json.Encode(Path.Combine(folder,"expected-patch.png"))+"),new PNGSaveOptions(),true,Extension.LOWERCASE);return {profile:copy.colorProfileName,width:copy.width.as('px'),height:copy.height.as('px')};}finally{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument=previous;}");
        File.WriteAllText(Path.Combine(folder,"corrections.json"),Json.Encode(new{noop=noop.ContainsKey("corrections")?noop["corrections"]:null,changed=changed.ContainsKey("corrections")?changed["corrections"]:null}));
        var second=new Dictionary<string,object>(meta);second["variant"]=2;BatchLayer.SetCanvas(second,Path.Combine(folder,"changed-patch.png"),meta);
        At(b,"return true;");layer=BatchLayer.Apply(Path.Combine(folder,"changed-patch.png"),second,layer,new[]{Json.Str(meta,"containerFile")},true);
        Check(layer==Convert.ToInt32(report["firstLayerId"]),"both variants remain in the same outer smart-object layer");
        Check(working==Working(),"second comp return restores B document/layer/history");
        Export("changed-composite.png");
        report["layerId"]=layer;report["meta"]=meta;report["secondMeta"]=second;report["workingUnchanged"]=true;report["providerCalled"]=false;
        report["targetAfter"]=At(a,"var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+layer+");var q=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')),t=q.getList(stringIDToTypeID('transform')),v=[];for(var i=0;i<t.count;i++)v.push(t.getDouble(i));return {layers:d.layers.length,transform:v,comp:q.getInteger(stringIDToTypeID('comp')),resolution:d.resolution};");
    }
    [STAThread]static void Main(string[] args) { Application.EnableVisualStyles();Application.Run(new ReturnPixelChainLive(args[0],args[1])); }
}
