using System;
using System.IO;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;
class ColorCastComposeTests:Form {
 readonly string root;readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
 protected override bool ShowWithoutActivation{get{return true;}}
 [STAThread]static void Main(string[] args){using(var log=new StreamWriter(args[2],false)){log.AutoFlush=true;Console.SetOut(log);Application.EnableVisualStyles();Application.Run(new ColorCastComposeTests(args[0]));}}
 ColorCastComposeTests(string path){root=Path.GetFullPath(path);ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ClientSize=new Size(640,480);Controls.Add(web);Load+=async delegate{try{await Start();}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;Close();}};}
 async Task Start(){
  var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"udf"));await web.EnsureCoreWebView2Async(env);
  web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-color-review.local",root,CoreWebView2HostResourceAccessKind.DenyCors);
  web.CoreWebView2.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
  web.CoreWebView2.WebResourceRequested+=(s,e)=>{var u=new Uri(e.Request.Uri);if(u.Host!="ps-color-review.local"&&u.Scheme!="data")e.Response=env.CreateWebResourceResponse(null,403,"Offline only","");};
  web.CoreWebView2.WebMessageReceived+=(s,e)=>{var result=Json.Object(e.WebMessageAsJson);foreach(string text in Json.Array(result,"checks"))Console.WriteLine("PASS: "+text);foreach(object item in Json.Array(result,"images")){var image=(System.Collections.Generic.Dictionary<string,object>)item;string data=Json.Str(image,"data");File.WriteAllBytes(Path.Combine(root,Json.Str(image,"name")+".png"),Convert.FromBase64String(data.Substring(data.IndexOf(',')+1)));}result.Remove("images");File.WriteAllText(Path.Combine(root,"evidence.json"),Json.Encode(result));if(Json.Str(result,"error").Length>0){Console.WriteLine("FAIL: "+Json.Str(result,"error"));Environment.ExitCode=1;}Close();};
  web.Source=new Uri("https://ps-color-review.local/review.html");
 }
}
