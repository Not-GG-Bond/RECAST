using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Offscreen developer fixture: checks HWND clipping and the browser's own PNG
// output. Does not capture the desktop or access any Photoshop window/document.
class TaskbarCornersTests : Form {
    [DllImport("gdi32.dll")]static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")]static extern bool PtInRegion(IntPtr region,int x,int y);
    [DllImport("user32.dll")]static extern int GetWindowRgn(IntPtr window,IntPtr region);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool GetLayeredWindowAttributes(IntPtr window,out uint key,out byte alpha,out uint flags);
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=Color.Transparent};
    readonly string root,output;TaskbarOpacity opacity;
    protected override bool ShowWithoutActivation{get{return true;}}
    [STAThread]static void Main(string[] args){NativeDpi.Initialize();Application.EnableVisualStyles();Application.Run(new TaskbarCornersTests(args[0],args[1]));}
    TaskbarCornersTests(string root,string output){
        this.root=root;this.output=output;Directory.CreateDirectory(output);
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(-28000,-28000);ClientSize=new Size(620,264);Controls.Add(web);
        Load+=async delegate{try{await Run();}catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}finally{if(opacity!=null)opacity.Dispose();Close();}};
    }
    void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    void Clip(Control control,float scale){
        IntPtr region=CreateRectRgn(0,0,1,1);
        try{
            Check(GetWindowRgn(control.Handle,region)==3,"Native rounded clip exists on "+control.GetType().Name+" at "+control.ClientSize+", scale "+scale);
            int inset=(int)(9*scale),top=(int)(2*scale),w=control.ClientSize.Width,h=control.ClientSize.Height;
            Check(!PtInRegion(region,inset,top) && !PtInRegion(region,w-1-inset,top) && !PtInRegion(region,inset,h-1-top) && !PtInRegion(region,w-1-inset,h-1-top),"All four exposed-corner locations are clipped on "+control.GetType().Name);
            Check(PtInRegion(region,w/2,h/2) && PtInRegion(region,w/2,1) && PtInRegion(region,1,h/2),"Rounded clip keeps the editor and straight edges interactive");
        }finally{DeleteObject(region);}
    }
    async Task<string> Eval(string code){return await web.CoreWebView2.ExecuteScriptAsync(code);}
    async Task Preview(string name){
        await Task.Delay(100);
        using(var buffer=new MemoryStream()){
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,buffer);buffer.Position=0;
            using(var bitmap=new Bitmap(buffer)){
                Check(bitmap.GetPixel(0,0).A==0 && bitmap.GetPixel(bitmap.Width-1,0).A==0 && bitmap.GetPixel(0,bitmap.Height-1).A==0 && bitmap.GetPixel(bitmap.Width-1,bitmap.Height-1).A==0,"Renderer corners are transparent, with no white backing: "+name);
                Check(bitmap.GetPixel(bitmap.Width/2,bitmap.Height/2).A==255,"Panel content stays opaque inside the rounded surface: "+name);
                bitmap.Save(Path.Combine(output,name+".png"));
            }
        }
    }
    async Task Run(){
        bool foregroundTaken=false;var monitor=new Timer{Interval=25};
        monitor.Tick+=delegate{uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);if(pid==(uint)System.Diagnostics.Process.GetCurrentProcess().Id)foregroundTaken=true;};monitor.Start();
        opacity=new TaskbarOpacity(this);TaskbarCorners.Apply(this,web,true,1);
        var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(output,"webview"));await web.EnsureCoreWebView2Async(environment);
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
        web.CoreWebView2.WebMessageReceived+=(s,e)=>{
            var request=Json.Object(e.WebMessageAsJson);object value=true;
            if(Json.Str(request,"command")=="ui-init")value=new{appearance="ios",theme="dark"};
            if(Json.Str(request,"command")=="init")value=new{settings=new{baseUrl="https://example.com/v1",imageModel="gemini-nano-banana-2.1",imageProtocol="gemini",resolution="auto"},models=ModelCatalog.Presets,panel=new{pinned=false}};
            web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(request,"id"),ok=true,value=value}));
        };
        web.Source=new Uri("https://ps-ai-canvas.local/index.html");
        bool ready=false;for(int i=0;i<300;i++){if(await Eval("Boolean(window.aiFillLayout && window.aiFillLayout.active())")=="true"){ready=true;break;}await Task.Delay(20);}Check(ready,"Actual bundled taskbar loaded in the private offscreen WebView");
        foreach(float scale in new[]{1f,1.25f,1.5f,2f})foreach(var size in new[]{new Size(520,200),new Size(1156,200),new Size(620,640),new Size(820,264)}){
            ClientSize=size;await Task.Delay(50);TaskbarCorners.Apply(this,web,true,scale);Clip(this,scale);Clip(web,scale);
        }
        foreach(string theme in new[]{"dark","light"})foreach(int width in new[]{520,1156}){
            ClientSize=new Size(width,200);TaskbarCorners.Apply(this,web,true,DeviceDpi/96f);
            await Eval("document.documentElement.dataset.theme='"+theme+"';");await Preview("taskbar-"+theme+"-"+width);
            await Eval("document.body.classList.add('taskbar-inactive');");opacity.SetActive(false);await Task.Delay(220);
            uint key,flags;byte alpha;Check(GetLayeredWindowAttributes(Handle,out key,out alpha,out flags) && alpha==TaskbarOpacity.IdleAlpha,"Idle transparency remains native at "+width+" in "+theme);Clip(web,DeviceDpi/96f);
            opacity.SetActive(true);await Task.Delay(220);await Eval("document.body.classList.remove('taskbar-inactive');");
        }
        ClientSize=new Size(620,640);TaskbarCorners.Apply(this,web,true,DeviceDpi/96f);await Eval("document.getElementById('settings-open').click();");
        foreach(string theme in new[]{"dark","light"}){await Eval("document.documentElement.dataset.theme='"+theme+"';");await Preview("settings-"+theme);}
        TaskbarCorners.Apply(this,web,false,1);Check(Region==null && web.Region==null,"Classic appearance clears both native clips");
        monitor.Stop();monitor.Dispose();
        Check(!foregroundTaken,"The private test process never took foreground focus during background verification");
    }
}
