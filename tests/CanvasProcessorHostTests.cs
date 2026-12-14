// Actual hidden FillBar + packaged page + ProcessImages. No Main/PS/provider/input on user desktop.
using System;using System.IO;using System.Drawing;using System.Drawing.Imaging;using System.Runtime.InteropServices;using System.Reflection;using System.Threading;using System.Threading.Tasks;using System.Windows.Forms;using System.Diagnostics;using System.Collections.Generic;using System.Security.Cryptography;using PSAICanvas;using Microsoft.Web.WebView2.WinForms;
class CanvasProcessorHostTests {
 static BindingFlags P=BindingFlags.Instance|BindingFlags.NonPublic;
 FillBar bar;WebView2 web;string output;int checks;
 [STAThread]static void Main(string[] a){using(var log=new StreamWriter(a[0],false)){log.AutoFlush=true;Console.SetOut(log);Environment.SetEnvironmentVariable("PSAIFILL_STARTUP_MODE","webview");Environment.SetEnvironmentVariable("PSAIFILL_PROPERTIES_PORT","0");Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",Path.Combine(a[1],"profile"));using(var pump=new Control()){var h=pump.Handle;pump.BeginInvoke((Action)(async()=>{var t=new CanvasProcessorHostTests{output=a[1]};try{await t.Run();Console.WriteLine("TOTAL "+t.checks+" PASS");}catch(Exception x){Console.WriteLine("FAIL "+x);Environment.ExitCode=1;}finally{if(t.bar!=null)t.bar.Dispose();Application.ExitThread();}}));Application.Run();}}}
 void Check(bool b,string n){if(!b)throw new Exception(n);checks++;Console.WriteLine("PASS "+n);}
 async Task<string> Js(string s){return await web.ExecuteScriptAsync(s);}
 async Task Until(string s){var end=DateTime.UtcNow.AddSeconds(15);while(await Js("Boolean("+s+")")!="true"){if(DateTime.UtcNow>end)throw new TimeoutException(s+"; dom="+await Js("({url:location.href,error:document.getElementById('error')?.textContent,bridge:!!window.aiFillChannelBridge,settings:window.aiFillChannelBridge?.settings()})"));await Task.Delay(25);}}
 string Image(bool shifted){const int w=4096,h=4096;using(var b=new Bitmap(w,h,PixelFormat.Format32bppArgb)){var bits=b.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,b.PixelFormat);try{var row=new byte[w*4];for(int y=0;y<h;y++){for(int x=0;x<w;x++){int i=x*4;for(int k=0;k<3;k++){int v=(int)Math.Round(120+28*Math.Sin(x/8.3+k*.8)+21*Math.Cos(y/7.1+k*.3)+16*Math.Sin((x+y)/13.1));if(shifted)v+=new[]{12,-4,7}[k];row[i+2-k]=(byte)v;}row[i+3]=255;}Marshal.Copy(row,0,IntPtr.Add(bits.Scan0,y*bits.Stride),row.Length);}}finally{b.UnlockBits(bits);}using(var m=new MemoryStream()){b.Save(m,ImageFormat.Png);return ApiClient.DataUrl(m.ToArray());}}}
 async Task Run(){
  Directory.CreateDirectory(output);Directory.CreateDirectory(Path.Combine(output,"profile"));File.WriteAllText(Path.Combine(output,"profile/settings.json"),Json.Encode(new{baseUrl="https://example.invalid/v1",imageModel="gemini-nano-banana-2.1",imageProtocol="gemini",generationChannel="api",geminiExtra="{}"}));bar=new FillBar(new EventWaitHandle(false,EventResetMode.AutoReset));var h=bar.Handle;web=(WebView2)typeof(FillBar).GetField("web",P).GetValue(bar);
  await (Task)typeof(FillBar).GetMethod("Initialize",P).Invoke(bar,null);
  await Until("!!window.aiFillChannelBridge && !document.getElementById('settings-open').disabled");
  Check(!bar.Visible,"real host and page initialized without Show or Photoshop");
  string source=await Task.Run(()=>Image(false)),raw=await Task.Run(()=>Image(true));
  await Js("window.__beats=[];window.__inputEvents=[];window.__last=performance.now();window.__hb=setInterval(()=>{let n=performance.now();__beats.push(n-__last);__last=n},10);document.getElementById('prompt').addEventListener('input',e=>__inputEvents.push({time:performance.now(),trusted:e.isTrusted,value:e.target.value}));document.getElementById('prompt').value='';document.getElementById('prompt').focus()");
  var ticks=new List<double>();var sw=Stopwatch.StartNew();double last=0;var timer=new System.Windows.Forms.Timer{Interval=16};timer.Tick+=(s,e)=>{double n=sw.Elapsed.TotalMilliseconds;ticks.Add(n-last);last=n;};timer.Start();
  var plan=new GenerationPlan{width=4096,height=4096,paddedWidth=4096,paddedHeight=4096,applyUserPreset=true,colorMatchIntent="preserve-original"};
  var method=typeof(FillBar).GetMethod("ProcessImages",P);long start=sw.ElapsedMilliseconds;
  var job=(Task)method.Invoke(bar,new object[]{"compose",new[]{raw},null,plan,source,false,true,CancellationToken.None,true});
  var inputRoundtrips=new List<double>();int whileBusy=0;for(int i=0;i<8;i++){await Task.Delay(120);bool running=!job.IsCompleted;var sent=Stopwatch.StartNew();await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",Json.Encode(new{text="a"}));inputRoundtrips.Add(sent.Elapsed.TotalMilliseconds);if(running)whileBusy++;}
  await job;long elapsed=sw.ElapsedMilliseconds-start;await Task.Delay(50);timer.Stop();await Js("clearInterval(__hb)");
  var result=job.GetType().GetProperty("Result").GetValue(job,null);string[] images=(string[])result.GetType().GetField("Images").GetValue(result);byte[] png=Convert.FromBase64String(images[0].Substring(images[0].IndexOf(',')+1));File.WriteAllBytes(Path.Combine(output,"composite.png"),png);
  string dom=await Js("({maxGap:Math.max(...__beats),events:__inputEvents,value:document.getElementById('prompt').value})");File.WriteAllText(Path.Combine(output,"dom.json"),dom);
  var d=Json.Object(dom);double maxNative=0;foreach(var n in ticks)maxNative=Math.Max(n,maxNative);
  var measurement=new{version=BuildInfo.Version,display=BuildInfo.DisplayVersion,elapsedMs=elapsed,nativeMaxGap=maxNative,rendererMaxGap=Convert.ToDouble(d["maxGap"]),inputsDuringWork=whileBusy,inputRoundtripsMs=inputRoundtrips.ToArray(),rendererTimerBoundary="hidden Chromium page timers may be throttled; do not use as UI latency",pngSha256=BitConverter.ToString(SHA256.Create().ComputeHash(png)).Replace("-","").ToLowerInvariant(),actualPhotoshop=false,windowShown=bar.Visible};
  File.WriteAllText(Path.Combine(output,"measurement.json"),Json.Encode(measurement));Console.WriteLine("MEASUREMENT "+Json.Encode(measurement));
  Check(whileBusy>=2,"trusted text input overlaps actual 4K host processing");
  Check(Json.Str(d,"value")=="aaaaaaaa"&&Json.Array(d,"events").Length==8,"all eight typed characters survive processing");
  foreach(var e in Json.Array(d,"events"))Check(Json.Bool((Dictionary<string,object>)e,"trusted"),"CDP text event is trusted");
  Check(png.Length>0,"actual ProcessImages returns final PNG");
  var normalizers=(System.Collections.IDictionary)typeof(FillBar).GetField("normalizers",P).GetValue(bar);Check(normalizers.Count==0,"actual idle accounting cleared after large operation");
  Check(!bar.Visible,"actual taskbar never shown during test");
 }
}
