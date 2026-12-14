// Opt-in paid regression against the user's current provider. No changes to
// their document, result history, settings or credential files.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;
class LiveSelectionSeamTests : Form {
 readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};readonly string root,folder;readonly bool scene,offline;
 TaskCompletionSource<Dictionary<string,object>> normalized;bool started;
 protected override bool ShowWithoutActivation{get{return true;}}
 LiveSelectionSeamTests(string path,string fixture=null,bool offlineOnly=false){scene=fixture!=null;offline=offlineOnly;root=Path.GetFullPath(path);folder=fixture??Path.Combine(root,"test-results","seam-0385");Location=new Point(-32000,-32000);ShowInTaskbar=false;ClientSize=new Size(820,300);Controls.Add(web);Load+=async delegate{try{
  await web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"web-profile-"+Guid.NewGuid().ToString("N"))));
  web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",scene?Path.Combine(folder,"web"):Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
  web.CoreWebView2.WebMessageReceived+=Message;
  web.CoreWebView2.NavigationCompleted+=async delegate{if(started)return;started=true;try{if(scene)await RunScene();else await Run();}catch(Exception e){Console.WriteLine(e.GetType().Name+": "+e.Message);Environment.ExitCode=1;}finally{Close();}};
  web.Source=new Uri("https://ps-ai-canvas.local/index.html");
 }catch(Exception e){Console.WriteLine(e.Message);Environment.ExitCode=1;Close();}};}
 [STAThread]static void Main(string[] args){Application.Run(new LiveSelectionSeamTests(args[0],args.Length>1?args[1]:null,args.Length>2 && args[2]=="--offline"));}
 void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){var m=Json.Object(e.WebMessageAsJson);string cmd=Json.Str(m,"command");if(cmd=="normalized"){normalized.TrySetResult((Dictionary<string,object>)m["data"]);}web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(m,"id"),ok=true,value=cmd=="init"?(object)new{settings=new{},models=new object[0],apiKey=""}:true}));}
 string Data(string name){return ApiClient.DataUrl(File.ReadAllBytes(Path.Combine(folder,name)));}
 void Save(string name,string data){File.WriteAllBytes(Path.Combine(folder,name),Convert.FromBase64String(data.Substring(data.IndexOf(',')+1)));}
 async Task<Dictionary<string,object>> Process(string op,string image,string mask,GenerationPlan plan,string reference,bool expand=false,bool smart=false){normalized=new TaskCompletionSource<Dictionary<string,object>>();web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{operation=op,normalizeId=Guid.NewGuid().ToString("N"),images=new[]{image},mask=mask,reference=reference,plan=plan,width=plan.width,height=plan.height,autoExpand=expand,fullImage=false,smartOutpaint=smart}));var timeout=Task.Delay(30000);if(await Task.WhenAny(normalized.Task,timeout)==timeout)throw new Exception("WebView timeout");var result=await normalized.Task;if(Json.Str(result,"error").Length>0)throw new Exception(Json.Str(result,"error"));return result;}
 // Opt-in live test. Each fixture has its own PS-captured source, mask and metadata.
 async Task RunScene(){
  var meta=Json.Object(File.ReadAllText(Path.Combine(folder,"meta.json")));
  bool expand=Json.Bool(meta,"autoExpand"),smart=Json.Bool(meta,"smartOutpaint");string sample=Json.Str(meta,"sample","1"),rawName=sample=="1"?"raw.png":"raw-"+sample+".png",promptName=sample=="1"?"prompt.txt":"prompt-"+sample+".txt";
  var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PSAIFill");
  // Offline replay must never depend on the user's live settings or credentials,
  // and cannot silently become a paid request when a fixture is incomplete.
  if(offline && !File.Exists(Path.Combine(folder,"raw.png")))throw new InvalidDataException("Offline replay requires a saved raw.png.");
  var settings=offline?new Dictionary<string,object>():Json.Object(File.ReadAllText(Path.Combine(profile,"settings.json")));
  settings["imageModel"]="gemini-3-pro-image-preview";
  if(smart)settings["colorPreset"]="none";
  var plan=offline?new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<GenerationPlan>(File.ReadAllText(Path.Combine(folder,"plan.json"))):GenerationPlan.Create(settings,Convert.ToInt32(meta["pixelWidth"]),Convert.ToInt32(meta["pixelHeight"]));
  if(!offline){
   plan.outpaintOverlap=expand?.1:0;plan.selectionFeatherFraction=expand?0:.1;
   plan.canvasEdges=expand?new[]{"left","top","bottom","right"}:new string[0];
   plan.applyUserPreset=ColorPreset.Selected(settings)==ColorPreset.Id;
  }
  string source=Data("source.png");
  var prep=await Process("prepare",source,Data("mask.png"),plan,null,expand,smart);
  var inputs=Json.Array(prep,"images");
  if(smart)plan.outpaintOverlap=OutpaintContext.OverlapFraction(prep["context"] as Dictionary<string,object>);
  Save("target.png",(string)inputs[0]);Save("return-mask.png",Json.Str(prep,"mask"));Save("guide.png",(string)inputs[1]);
  var anchors=new System.Collections.Generic.List<string>{(string)inputs[0]};
  if(expand)anchors.Add(Json.Str(prep,"detailAnchor"));
  else { anchors.Add(Data("preview.png"));anchors.Add(Json.Str(prep,"selectionContext")); }
  string instruction=smart?"智能扩图：只补全原图实际画布边界之外的透明或蒙版允许区域。以第一张完整原图为唯一场景依据；原图已有像素、主体数量、轮廓、位置、结构与颜色保持不变。逐边观察实际边界，只延续紧邻边缘可见的材质、线条、透视、纹理、光照和明暗；若边缘是无特征白墙，就延续同一面白墙及其现有明暗，不推断墙后结构。输入图中看不到的开口、窗户、百叶、栏杆、家具或装饰均不得新增；这些词仅举例说明禁止臆造，并非生成目标。不得裁切、抹平、拉伸、重复或重绘原主体，不改变原图区域色调。新增区域只做与相邻边缘相容的自然延续，不模糊或覆盖原图边界。返回完整扩展画面。":expand?"自然延续原图，补全扩展画布的空白区域，匹配原图透视、光照、纹理与背景，保持已有主体和构图不变。":"碗内增加一些鸡蛋";
  var prompt=await GenerationPromptBatch.Prepare(null,null,"direct",instruction,source,new ReferenceInput[0],false,expand,1,null,null,CancellationToken.None,!expand,!expand,!expand?anchors[1]:null,!expand?anchors[2]:null);
  File.WriteAllText(Path.Combine(folder,promptName),prompt.Prompts[0]);
  string raw;
  if(File.Exists(Path.Combine(folder,rawName)))raw=Data(rawName);
  else using(var api=new ApiClient()){
    string key=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(profile,"credential.bin")),null,DataProtectionScope.CurrentUser));
    var context=(Dictionary<string,object>)prep["context"];
    var guide=Json.Str(context,"rectangleGuide");
    File.WriteAllText(Path.Combine(folder,"guidance.txt"),guide.Length>0?guide:"visual mask");
    var result=await api.Generate(settings,key,prompt.Prompts[0],anchors.ToArray(),plan.size,CancellationToken.None,(string)inputs[1],guide);raw=result[0];Save(rawName,raw);
  }
  var composed=await Process("compose",raw,Json.Str(prep,"mask"),plan,source,expand,smart);
  string patchName=sample=="1"?"patch.png":"patch-"+sample+".png",correctionName=sample=="1"?"correction.json":"correction-"+sample+".json";
  Save(patchName,(string)Json.Array(composed,"images")[0]);File.WriteAllText(Path.Combine(folder,correctionName),Json.Encode(composed["corrections"]));
  File.WriteAllText(Path.Combine(folder,"plan.json"),Json.Encode(plan));
  string previewName=sample=="1"?"composite-preview.png":"composite-preview-"+sample+".png";
  var correctionList=Json.Array(composed,"corrections");var correction=correctionList.Length>0?correctionList[0] as Dictionary<string,object>:null;var bleed=correction!=null && correction.ContainsKey("bleed")?correction["bleed"] as Dictionary<string,object>:null;
  using(var original=new Bitmap(Path.Combine(folder,"source.png")))using(var patch=new Bitmap(Path.Combine(folder,patchName)))using(var output=new Bitmap(original.Width,original.Height,PixelFormat.Format32bppArgb))using(var graphics=Graphics.FromImage(output)){
   graphics.DrawImageUnscaled(original,0,0);
   if(bleed==null)throw new InvalidDataException("Smart outpaint composite preview requires production bleed coordinates.");
   int nativeX=Convert.ToInt32(bleed["nativeX"]),nativeY=Convert.ToInt32(bleed["nativeY"]);double targetX=Convert.ToDouble(bleed["targetX"]),targetY=Convert.ToDouble(bleed["targetY"]);
   var bounds=Json.Array(meta,"bounds");float left=bounds.Length==4?(float)Convert.ToDouble(bounds[0]):0,top=bounds.Length==4?(float)Convert.ToDouble(bounds[1]):0;
   float targetWidth=bounds.Length==4?(float)(Convert.ToDouble(bounds[2])-Convert.ToDouble(bounds[0])):original.Width;
   float targetHeight=bounds.Length==4?(float)(Convert.ToDouble(bounds[3])-Convert.ToDouble(bounds[1])):original.Height;
   var sourceRect=new Rectangle(nativeX,nativeY,patch.Width-nativeX*2,patch.Height-nativeY*2);
   var destRect=new RectangleF(left,top,targetWidth,targetHeight);
   graphics.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceOver;graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;graphics.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
   graphics.DrawImage(patch,destRect,sourceRect,GraphicsUnit.Pixel);output.Save(Path.Combine(folder,previewName),ImageFormat.Png);
   if(smart){int nonOpaque=0,changedOpaque=0,maxDelta=0;for(int y=0;y<original.Height;y++)for(int x=0;x<original.Width;x++){Color s=original.GetPixel(x,y),q=output.GetPixel(x,y);if(q.A<255)nonOpaque++;if(s.A==255){int delta=Math.Max(Math.Abs(s.R-q.R),Math.Max(Math.Abs(s.G-q.G),Math.Abs(s.B-q.B)));if(delta>0)changedOpaque++;maxDelta=Math.Max(maxDelta,delta);}}Console.WriteLine("PIXEL_REPLAY model="+patch.Width+"x"+patch.Height+" document="+original.Width+"x"+original.Height+" alpha<255="+nonOpaque+" opaque-source-changed="+changedOpaque+" max-rgb-delta="+maxDelta);if(nonOpaque!=0||changedOpaque!=0)throw new InvalidDataException("Smart outpaint pixel-grid replay failed full alpha / exact opaque-source preservation.");}
  }
 }
 async Task Run(){
  string profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PSAIFill");
  var settings=Json.Object(File.ReadAllText(Path.Combine(profile,"settings.json")));settings["resolution"]="2K";
  string key=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(profile,"credential.bin")),null,DataProtectionScope.CurrentUser));
  var plan=GenerationPlan.Create(settings,748,616);plan.selectionFeatherFraction=.1;plan.canvasEdges=new string[0];
  string source=Data("source.png");var prep=await Process("prepare",source,Data("original-mask.png"),plan,null);
  var input=Json.Array(prep,"images");Save("prepared-source.png",(string)input[0]);Save("generation-mask.png",(string)input[1]);Save("return-mask.png",Json.Str(prep,"mask"));
  File.WriteAllText(Path.Combine(folder,"plan.json"),Json.Encode(plan));Console.WriteLine("Prepared exact source crop and separate masks; requesting 2 paid results.");
  using(var api=new ApiClient()){
   var tasks=new Task<string[]>[2];for(int i=0;i<2;i++)tasks[i]=api.Generate(settings,key,"仅在蒙版指定的编辑范围内增加一些料汁；料汁附着在现有完整鸡皮表面，保留烤鸡完整外形，不要挖洞或切开。",new[]{(string)input[0]},plan.size,CancellationToken.None,(string)input[1]);
   for(int i=0;i<2;i++){var outputs=await tasks[i];Save("raw-"+(i+1)+".png",outputs[0]);var composed=await Process("compose",outputs[0],Json.Str(prep,"mask"),plan,source);Save("patch-"+(i+1)+".png",(string)Json.Array(composed,"images")[0]);File.WriteAllText(Path.Combine(folder,"correction-"+(i+1)+".json"),Json.Encode(composed["corrections"]));Console.WriteLine("Saved raw response and production-composed patch "+(i+1));}
  }
 }
}
