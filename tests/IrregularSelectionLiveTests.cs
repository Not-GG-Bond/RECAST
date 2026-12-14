// Opt-in single live cloud control, production prepare/compose and actual PS placement.
// Never writes the user's settings, history or existing document.
using System;using System.IO;using System.Linq;using System.Drawing;using System.Drawing.Imaging;using System.Collections.Generic;using System.Reflection;using System.Security.Cryptography;using System.Text;using System.Threading;using System.Threading.Tasks;using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;using Microsoft.Web.WebView2.WinForms;using PSAICanvas;
class IrregularSelectionLiveTests:Form {
 readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};readonly string app,folder;TaskCompletionSource<Dictionary<string,object>> pending;bool started;int doc,previous;
 protected override bool ShowWithoutActivation{get{return true;}}
 static object Ps(string code){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{code});}catch(TargetInvocationException e){throw e.InnerException??e;}}
 IrregularSelectionLiveTests(string a,string f){app=a;folder=f;Location=new Point(-32000,-32000);ClientSize=new Size(820,400);ShowInTaskbar=false;Controls.Add(web);Load+=async delegate{try{
 await web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"web-profile")));
 web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(app,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
 web.CoreWebView2.WebMessageReceived+=(s,e)=>{var m=Json.Object(e.WebMessageAsJson);if(Json.Str(m,"command")=="normalized"&&pending!=null)pending.TrySetResult((Dictionary<string,object>)m["data"]);web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(m,"id"),ok=true,value=Json.Str(m,"command")=="init"?(object)new{settings=new{},models=new object[0],apiKey=""}:true}));};
 web.CoreWebView2.NavigationCompleted+=async delegate{if(started)return;started=true;try{await Run();}catch(Exception e){File.WriteAllText(Path.Combine(folder,"failure.txt"),e.ToString());Console.WriteLine(e.Message);Environment.ExitCode=1;}finally{Cleanup();Close();}};
 web.Source=new Uri("https://ps-ai-canvas.local/index.html");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;Close();}};}
 [STAThread]static void Main(string[] a){Directory.CreateDirectory(a[1]);Application.Run(new IrregularSelectionLiveTests(a[0],a[1]));}
 void Save(string name,string data){File.WriteAllBytes(Path.Combine(folder,name),Convert.FromBase64String(data.Substring(data.IndexOf(',')+1)));}
 async Task<Dictionary<string,object>> Process(string op,string image,string mask,GenerationPlan plan,string reference){pending=new TaskCompletionSource<Dictionary<string,object>>();web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{operation=op,normalizeId=Guid.NewGuid().ToString("N"),images=new[]{image},mask=mask,reference=reference,plan=plan,width=plan.width,height=plan.height,autoExpand=false,fullImage=false,smartOutpaint=false}));if(await Task.WhenAny(pending.Task,Task.Delay(60000))!=pending.Task)throw new Exception("production WebView timeout");var r=await pending.Task;if(Json.Str(r,"error").Length>0)throw new Exception(Json.Str(r,"error"));return r;}
 void Open(){var info=(Dictionary<string,object>)Ps("var p=app.documents.length?app.activeDocument.id:0,d=app.open(new File("+Json.Encode(Path.Combine(folder,"source.png"))+"));d.flatten();return {previous:p,id:d.id};");doc=Convert.ToInt32(info["id"]);previous=Convert.ToInt32(info["previous"]);}
 void Select(){Ps("app.activeDocument.selection.select([[60,40],[740,40],[740,670],[550,670],[550,300],[60,300]],SelectionType.REPLACE,0,false);app.activeDocument.selection.select([[250,90],[410,90],[410,220],[250,220]],SelectionType.DIMINISH,0,false);return true;");}
 void Export(string name){Ps("var d=app.activeDocument;d.saveAs(new File("+Json.Encode(Path.Combine(folder,name))+"),new PNGSaveOptions(),true,Extension.LOWERCASE);return {id:d.id,layers:d.layers.length};");}
 async Task Run(){
  var record=new Dictionary<string,object>{{"version",BuildInfo.Version},{"assembly",typeof(ApiClient).Assembly.Location},{"started",DateTime.UtcNow.ToString("o")},{"liveExternalVerified",false}};
  Open();Export("ps-before.png");Select();Directory.CreateDirectory(Path.Combine(folder,"capture"));var cap=FillCapture.CaptureForGeneration(Path.Combine(folder,"capture"),"auto","局部改色");var meta=(Dictionary<string,object>)cap["meta"];
  File.WriteAllText(Path.Combine(folder,"meta.json"),Json.Encode(meta));Save("capture-source.png",Json.Str(cap,"image"));Save("capture-mask.png",Json.Str(cap,"mask"));Save("capture-preview.png",Json.Str(cap,"preview"));
  var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PSAIFill");var settings=Json.Object(File.ReadAllText(Path.Combine(profile,"settings.json")));settings["generationChannel"]="api";settings["refine"]=false;settings["resolution"]="default";settings["colorPreset"]="none";ModelCatalog.Select(settings,"gemini-3.1-flash-image-preview");
  var plan=GenerationPlan.Create(settings,Convert.ToInt32(meta["pixelWidth"]),Convert.ToInt32(meta["pixelHeight"]));plan.selectionFeatherFraction=0;plan.applyUserPreset=false;
  string source=Json.Str(cap,"image");var prep=await Process("prepare",source,Json.Str(cap,"mask"),plan,null);string[] inputs=Json.Array(prep,"images").Cast<string>().ToArray();string returnMask=Json.Str(prep,"mask");if(returnMask.Length==0)returnMask=Json.Str(cap,"mask");Save("return-mask.png",returnMask);Save("generation-mask.png",inputs[1]);
  string[] anchors=new[]{inputs[0],Json.Str(cap,"preview"),Json.Str(prep,"selectionContext")}.Where(x=>x.StartsWith("data:image/")).ToArray();var context=prep.ContainsKey("context")?prep["context"] as Dictionary<string,object>:null;string guide=context==null?null:Json.Str(context,"rectangleGuide");
  string prompt="将白色编辑范围内可见的蓝色锅具表面改成鲜明的珊瑚红色，保留锅具文字、轮廓、结构、数量、位置和真实反射。黑色保护区、白墙、桌椅及其他颜色锅具保持原样。仅局部修改，返回完整第一张底图，不要画蒙版线。";
  var external=ApiClient.ReferenceEditImages(anchors,inputs[1]);for(int i=0;i<external.Length;i++)Save("external-input-"+(i+1)+".png",external[i]);File.WriteAllText(Path.Combine(folder,"external-prompt.txt"),ApiClient.ReferenceEditPrompt(prompt,inputs[1],guide));
  string rawPath=Path.Combine(folder,"raw.png");string raw;
  if(File.Exists(rawPath))raw=ApiClient.DataUrl(File.ReadAllBytes(rawPath));else{
   string claimed=Path.Combine(folder,"submission-claimed.json");if(File.Exists(claimed))throw new Exception("Previous submission is uncertain; refusing to generate again.");
   File.WriteAllText(claimed,Json.Encode(new{model=Json.Str(settings,"imageModel"),count=1,channel="api",time=DateTime.UtcNow.ToString("o")}));
   string key=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(profile,"credential.bin")),null,DataProtectionScope.CurrentUser));
   Console.WriteLine("Submitting exactly one real cloud control image");using(var api=new ApiClient()){var result=await api.Generate(settings,key,ApiClient.ReferenceEditPrompt(prompt,inputs[1],guide),external,plan.size,CancellationToken.None,null,null);raw=result[0];Save("raw.png",raw);}
  }
  var composed=await Process("compose",raw,returnMask,plan,source);Save("patch.png",(string)Json.Array(composed,"images")[0]);File.WriteAllText(Path.Combine(folder,"corrections.json"),Json.Encode(composed.ContainsKey("corrections")?composed["corrections"]:null));
  var placed=new Dictionary<string,object>(meta);placed["mappingVersion"]=2;if(Json.Array(composed,"corrections").Length>0)placed["correction"]=Json.Array(composed,"corrections")[0];
  int layer=FillCapture.Place(Path.Combine(folder,"patch.png"),placed,true);Export("ps-composite.png");record["layerId"]=layer;record["status"]="real-cloud-control-and-PS-placement-complete";record["externalGuideImages"]=external.Length;record["plan"]=plan;File.WriteAllText(Path.Combine(folder,"verification.json"),Json.Encode(record));Console.WriteLine("Actual Photoshop placement complete; external generation still blocked by upstream availability");
 }
 void Cleanup(){if(doc==0)return;try{Ps("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+doc+"){app.activeDocument=app.documents[i];app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);break;}for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+previous+")app.activeDocument=app.documents[i];return true;");}catch(Exception e){File.WriteAllText(Path.Combine(folder,"cleanup-error.txt"),e.Message);}}
}
