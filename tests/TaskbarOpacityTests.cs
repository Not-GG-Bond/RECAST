// A real WebView2 child is SetParent'ed into a separate checkerboard process.
// Screenshots measure the composed desktop pixels, not a WebView-only preview.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class TaskbarOpacityTests : Form {
    [StructLayout(LayoutKind.Sequential)]struct NativePoint {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]struct NativeRect {public int Left,Top,Right,Bottom;public override string ToString(){return Left+","+Top+".."+Right+","+Bottom;}}
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetParent(IntPtr child,IntPtr parent);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr child);
    [DllImport("user32.dll")]static extern IntPtr GetWindowLongPtrW(IntPtr window,int index);
    [DllImport("user32.dll")]static extern IntPtr SetWindowLongPtrW(IntPtr window,int index,IntPtr value);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr window,ref NativePoint point);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder name,int count);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out NativeRect rect);
    [DllImport("user32.dll",SetLastError=true)]static extern bool GetLayeredWindowAttributes(IntPtr window,out uint key,out byte alpha,out uint flags);
    [DllImport("dwmapi.dll")]static extern int DwmFlush();
    static readonly Color Foreground=Color.FromArgb(51,68,90);
    static readonly Color BackA=Color.FromArgb(34,184,84),BackB=Color.FromArgb(200,54,166);
    readonly WebView2 web=new WebView2{Dock=DockStyle.Fill};
    readonly string output;
    Process fixture;
    IntPtr fixtureHandle;
    TaskbarOpacity opacity;
    protected override bool ShowWithoutActivation {get{return true;}}
    [STAThread]static void Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        if(args.Length>0 && args[0]=="--fixture"){Application.Run(new Checkerboard(int.Parse(args[1])));return;}
        Application.Run(new TaskbarOpacityTests(Path.GetFullPath(args[0])));
    }
    TaskbarOpacityTests(string folder){
        output=folder;Directory.CreateDirectory(output);
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
        Location=new Point(-32000,-32000);ClientSize=new Size(320,200);Controls.Add(web);
        Load+=async delegate{try{await Run();}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}finally{if(opacity!=null)opacity.Dispose();if(IsHandleCreated)SetParent(Handle,IntPtr.Zero);web.Dispose();Close();if(fixture!=null){try{fixture.Kill();fixture.WaitForExit(3000);}catch(InvalidOperationException){}fixture.Dispose();}Application.ExitThread();}};
    }
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    void Attach(){
        long style=GetWindowLongPtrW(Handle,-16).ToInt64();
        SetWindowLongPtrW(Handle,-16,new IntPtr((style & ~0x80000000L)|0x40000000L));
        SetParent(Handle,fixtureHandle);SetWindowPos(Handle,IntPtr.Zero,80,80,320,200,0x0050);
        Check(GetParent(Handle)==fixtureHandle,"fixture hosts the WebView2 taskbar as a cross-process native child");
    }
    byte NativeAlpha(){uint key,flags;byte alpha;Check(GetLayeredWindowAttributes(Handle,out key,out alpha,out flags) && (flags&2)!=0,"native window exposes a uniform alpha value");return alpha;}
    async Task Settle(bool active,byte target){
        opacity.SetActive(active);
        var watch=Stopwatch.StartNew();
        while(opacity.CurrentAlpha!=target && watch.ElapsedMilliseconds<1500)await Task.Delay(20);
        Check(opacity.CurrentAlpha==target,"animation settles at "+target+" alpha within 1.5 seconds");
        Check(NativeAlpha()==target,"native window alpha equals the opacity controller target "+target);
        await Task.Delay(100);DwmFlush();
    }
    Bitmap CaptureDesktop(string name){
        var point=new NativePoint();Check(ClientToScreen(Handle,ref point),"child screen coordinates are available for pixel verification");
        var bitmap=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppArgb);
        using(var graphics=Graphics.FromImage(bitmap))graphics.CopyFromScreen(point.X,point.Y,0,0,bitmap.Size,CopyPixelOperation.SourceCopy);
        bitmap.Save(Path.Combine(output,name+".png"),ImageFormat.Png);return bitmap;
    }
    static int Distance(Color one,Color two){return Math.Max(Math.Abs(one.R-two.R),Math.Max(Math.Abs(one.G-two.G),Math.Abs(one.B-two.B)));}
    static Color Blend(Color back,byte alpha){return Color.FromArgb((Foreground.R*alpha+back.R*(255-alpha)+127)/255,(Foreground.G*alpha+back.G*(255-alpha)+127)/255,(Foreground.B*alpha+back.B*(255-alpha)+127)/255);}
    static string Describe(IntPtr handle){uint pid;GetWindowThreadProcessId(handle,out pid);var name=new StringBuilder(128);GetClassName(handle,name,name.Capacity);NativeRect rect;GetWindowRect(handle,out rect);return handle.ToInt64()+" "+name+" pid="+pid+" parent="+GetParent(handle).ToInt64()+" rect="+rect;}
    void CheckHitTesting(string name){
        Check((GetWindowLongPtrW(Handle,-20).ToInt64()&0x20)==0,"native taskbar does not enable WS_EX_TRANSPARENT: "+name);
        foreach(var sample in new[]{new Point(40,40),new Point(260,160)}){
            var point=new NativePoint{X=sample.X,Y=sample.Y};Check(ClientToScreen(Handle,ref point),"native hit-test screen coordinates are available");
            IntPtr hit=WindowFromPoint(point);
            Console.WriteLine("HIT: "+name+" "+sample+" screen="+point.X+","+point.Y+" hit="+Describe(hit)+" owner="+Describe(Handle)+" fixture="+Describe(fixtureHandle));
            Check(hit==Handle || IsChild(Handle,hit),"native hit testing stays inside the taskbar subtree over "+(sample.X<160?"the PNG image":"blank WebView content")+": "+name);
            Check(hit!=fixtureHandle,"taskbar input does not pass through to the checkerboard parent: "+name);
        }
    }
    void CheckPixels(string name,byte alpha){
        CheckHitTesting(name);
        using(var image=CaptureDesktop(name)){
            Color one=image.GetPixel(40,40),two=image.GetPixel(120,40);
            Console.WriteLine("PIXELS: "+name+" first="+one+" second="+two+" expected="+Blend(BackA,alpha)+" / "+Blend(BackB,alpha));
            Check(Distance(one,Blend(BackA,alpha))<=12 && Distance(two,Blend(BackB,alpha))<=12,"desktop pixels match alpha composition over both checkerboard colors: "+name);
            if(alpha<255)Check(Distance(one,two)>=Math.Max(1,Distance(Blend(BackA,alpha),Blend(BackB,alpha))-12),"inactive native surface matches its predicted background transmission");
            else Check(Distance(one,two)<=4 && Distance(one,Foreground)<=8,"active WebView2 surface fully covers both underlying colors");
        }
    }
    async Task Run(){
        fixture=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--fixture "+Process.GetCurrentProcess().Id){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true});
        string ready=await fixture.StandardOutput.ReadLineAsync();Check(ready!=null && ready.StartsWith("READY:"),"independent checkerboard process is ready");
        fixtureHandle=new IntPtr(long.Parse(ready.Substring(6)));Attach();
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(output,"webview"));
        await web.EnsureCoreWebView2Async(env);bool navigated=false;
        web.CoreWebView2.NavigationCompleted+=(s,e)=>{if(e.IsSuccess)navigated=true;};
        string image;
        using(var bitmap=new Bitmap(320,200))using(var buffer=new MemoryStream()){
            using(var graphics=Graphics.FromImage(bitmap))graphics.Clear(Foreground);
            bitmap.Save(buffer,ImageFormat.Png);image=Convert.ToBase64String(buffer.ToArray());
        }
        web.CoreWebView2.NavigateToString("<!doctype html><html style='background:#000'><body style='margin:0;width:100vw;height:100vh;overflow:hidden'><img id='sample' style='display:block;width:160px;height:120px' src='data:image/png;base64,"+image+"'></body></html>");
        for(int i=0;i<200&&!navigated;i++)await Task.Delay(20);Check(navigated,"real WebView2 content has rendered inside the foreign parent");await Task.Delay(300);
        Check(await web.CoreWebView2.ExecuteScriptAsync("Boolean(document.getElementById('sample').complete && document.getElementById('sample').naturalWidth===320)")=="true","screen samples lie inside a decoded PNG image in WebView2, independently of its black page background");
        opacity=new TaskbarOpacity(this);
        await Settle(true,255);CheckPixels("active",255);
        await Settle(false,TaskbarOpacity.IdleAlpha);CheckPixels("inactive",TaskbarOpacity.IdleAlpha);
        opacity.SetReadingSurface(true);await Settle(false,TaskbarOpacity.ReadingAlpha);CheckPixels("reading-inactive",TaskbarOpacity.ReadingAlpha);
        opacity.SetReadingSurface(false);await Settle(false,TaskbarOpacity.IdleAlpha);
        await Settle(true,255);CheckPixels("reactivated",255);
        await Settle(false,TaskbarOpacity.IdleAlpha);
        IntPtr previous=Handle;RecreateHandle();Attach();await Task.Delay(350);
        Check(Handle!=previous,"test exercises native taskbar handle reconstruction");
        Check(opacity.CurrentAlpha==TaskbarOpacity.IdleAlpha && NativeAlpha()==TaskbarOpacity.IdleAlpha,"idle alpha reapplies after handle reconstruction");CheckPixels("recreated-inactive",TaskbarOpacity.IdleAlpha);
        await Settle(true,255);CheckPixels("recreated-active",255);
        await Settle(false,TaskbarOpacity.IdleAlpha);
        var disposedOpacity=opacity;disposedOpacity.Dispose();opacity=null;await Task.Delay(100);DwmFlush();
        Check(disposedOpacity.CurrentAlpha==255 && NativeAlpha()==255,"disposing an inactive controller restores a fully opaque native surface");CheckPixels("disposed-active",255);
        disposedOpacity.SetActive(false);await Task.Delay(220);
        Check(NativeAlpha()==255,"disposed controller ignores later inactivity notifications");
        Console.WriteLine("PASS: true native WebView2 transparency, active restoration and recreated HWND verified over a cross-process checkerboard.");
    }
    sealed class Checkerboard : Form {
        readonly Timer lifetime=new Timer{Interval=500};
        protected override bool ShowWithoutActivation {get{return true;}}
        internal Checkerboard(int parentPid){
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;ClientSize=new Size(520,360);
            var area=Screen.PrimaryScreen.WorkingArea;Location=new Point(area.Left+24,area.Top+24);
            Shown+=delegate{Console.WriteLine("READY:"+Handle.ToInt64());Console.Out.Flush();};
            lifetime.Tick+=delegate{try{using(var parent=Process.GetProcessById(parentPid))if(parent.HasExited)Close();}catch(ArgumentException){Close();}};lifetime.Start();FormClosed+=delegate{lifetime.Dispose();};
        }
        protected override void OnPaint(PaintEventArgs e){for(int y=0;y<ClientSize.Height;y+=80)for(int x=0;x<ClientSize.Width;x+=80)using(var brush=new SolidBrush(((x/80+y/80)&1)==0?BackA:BackB))e.Graphics.FillRectangle(brush,x,y,80,80);}
    }
}
