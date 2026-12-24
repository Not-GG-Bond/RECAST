using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PSAICanvas {
// This window owns presentation, not a second result store or Photoshop writer.
public sealed class NativePropertiesWindow : Form {
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    const string Page=NativePropertiesTransport.Page;
    readonly WebView2 web=new WebView2();
    readonly string assets,data;
    readonly NativePropertiesTransport transport;
    readonly HashSet<ulong> blockedNavigations=new HashSet<ulong>();
    readonly Timer heightTimer=new Timer{Interval=15};
    int animStartHeight,animTargetHeight;
    DateTime animStartTime;
    string currentTheme="dark";
    bool dead;
    public bool Ready {get{return transport.Ready;}}
    public event Action<Exception> InitializationFailed;
    public NativePropertiesWindow(string assetFolder,string dataFolder,Func<string,Dictionary<string,object>,Task<object>> dispatcher,Func<Task<object>> healthReader,string theme="dark") {
        if(dispatcher==null || healthReader==null)throw new ArgumentNullException("dispatcher/healthReader");
        assets=Path.GetFullPath(assetFolder);data=Path.GetFullPath(dataFolder);
        currentTheme=theme=="light"?"light":"dark";
        transport=new NativePropertiesTransport(dispatcher,healthReader,Post,AnimateClientHeight);
        Text="RECAST 属性";ShowIcon=false;ClientSize=new Size(376,556);MinimumSize=new Size(300,250);
        ShowInTaskbar=false;StartPosition=FormStartPosition.CenterParent;BackColor=currentTheme=="light"?Color.FromArgb(244,245,247):Color.FromArgb(28,29,32);
        web.Dock=DockStyle.Fill;web.DefaultBackgroundColor=BackColor;Controls.Add(web);
        heightTimer.Tick+=OnHeightTick;
        HandleCreated+=delegate{ApplyWindowChrome(currentTheme);};
        Load+=async delegate{ApplyWindowChrome(currentTheme);await Initialize();};
        VisibleChanged+=delegate{transport.SetVisible(Visible);};
        FormClosed+=delegate{dead=true;heightTimer.Stop();heightTimer.Dispose();transport.Dispose();web.Dispose();};
    }
    void AnimateClientHeight(int logicalHeight) {
        if(dead || IsDisposed || !IsHandleCreated || WindowState!=FormWindowState.Normal)return;
        float scale=DeviceDpi>0?DeviceDpi/96f:1f;
        int scaled=(int)Math.Round(logicalHeight*scale);
        int maxWork=Math.Max(300,Screen.FromControl(this).WorkingArea.Height-80);
        int target=Math.Max(MinimumSize.Height,Math.Min(maxWork,scaled));
        if(Math.Abs(ClientSize.Height-target)<4)return;
        animStartHeight=ClientSize.Height;
        animTargetHeight=target;
        animStartTime=DateTime.UtcNow;
        if(!heightTimer.Enabled)heightTimer.Start();
    }
    void OnHeightTick(object sender,EventArgs e) {
        if(dead || IsDisposed || !IsHandleCreated){heightTimer.Stop();return;}
        double t=Math.Min(1.0,(DateTime.UtcNow-animStartTime).TotalMilliseconds/210.0);
        double eased=1.0-Math.Pow(1.0-t,3.0);
        int next=(int)Math.Round(animStartHeight+(animTargetHeight-animStartHeight)*eased);
        if(ClientSize.Height!=next)ClientSize=new Size(ClientSize.Width,next);
        if(t>=1.0){
            heightTimer.Stop();
            var work=Screen.FromControl(this).WorkingArea;
            if(Bottom>work.Bottom)Top=Math.Max(work.Top,work.Bottom-Height);
        }
    }
    void ApplyWindowChrome(string theme) {
        if(dead || IsDisposed || !IsHandleCreated)return;
        try {
            bool dark=theme!="light";
            int useDark=dark?1:0;
            DwmSetWindowAttribute(Handle,20,ref useDark,sizeof(int));
            int caption=dark?0x00201D1C:0x00F7F5F4;
            DwmSetWindowAttribute(Handle,35,ref caption,sizeof(int));
            int border=dark?0x00363330:0x00DCDCE0;
            DwmSetWindowAttribute(Handle,34,ref border,sizeof(int));
            int corner=2;
            DwmSetWindowAttribute(Handle,33,ref corner,sizeof(int));
        }catch{}
    }
    sealed class WindowOwner:IWin32Window {
        readonly IntPtr handle;
        public WindowOwner(IntPtr value){handle=value;}
        public IntPtr Handle {get{return handle;}}
    }
    public void Open(IntPtr owner) {
        if(dead || IsDisposed)throw new ObjectDisposedException("NativePropertiesWindow");
        if(Visible){if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;Activate();return;}
        if(owner==IntPtr.Zero)Show();else Show(new WindowOwner(owner));
    }
    public bool OwnsForeground(IntPtr foreground){return !dead && Visible && IsHandleCreated && foreground==Handle;}
    public void UpdateTheme(string theme) {
        if(dead || IsDisposed)return;
        currentTheme=theme=="light"?"light":"dark";
        var next=currentTheme=="light"?Color.FromArgb(244,245,247):Color.FromArgb(28,29,32);
        BackColor=next;
        ApplyWindowChrome(currentTheme);
        try{if(!web.IsDisposed)web.DefaultBackgroundColor=next;}catch(InvalidOperationException){}
    }
    protected override void Dispose(bool disposing) {
        if(disposing){dead=true;if(transport!=null)transport.Dispose();}
        base.Dispose(disposing);
    }
    async Task Initialize() {
        try {
            if(!File.Exists(Path.Combine(assets,"native.html")))throw new FileNotFoundException("属性窗页面缺失");
            var environment=await WebViewRuntime.Create(data);
            if(dead || IsDisposed)return;
            await web.EnsureCoreWebView2Async(environment);
            if(dead || IsDisposed)return;
            var core=web.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping("recast-properties.local",assets,CoreWebView2HostResourceAccessKind.DenyCors);
            core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.IsStatusBarEnabled=false;
            core.NewWindowRequested+=delegate(object s,CoreWebView2NewWindowRequestedEventArgs e){e.Handled=true;};
            core.PermissionRequested+=delegate(object s,CoreWebView2PermissionRequestedEventArgs e){e.State=CoreWebView2PermissionState.Deny;};
            core.NavigationStarting+=delegate(object s,CoreWebView2NavigationStartingEventArgs e){
                if(e.Uri!=Page){blockedNavigations.Add(e.NavigationId);e.Cancel=true;return;}
                // Invalidate replies before the replacement page can reuse ids.
                transport.Navigate();
            };
            core.NavigationCompleted+=delegate(object s,CoreWebView2NavigationCompletedEventArgs e){
                // Rejecting an external URL leaves the existing local page
                // alive. Its expected cancellation is not a page-load failure.
                if(blockedNavigations.Remove(e.NavigationId))return;
                if(!e.IsSuccess && !dead && !IsDisposed){var report=InitializationFailed;if(report!=null)report(new Exception("页面加载失败："+e.WebErrorStatus));}
            };
            core.WebMessageReceived+=Message;web.Source=new Uri(Page);
        }catch(Exception ex){if(!dead && !IsDisposed){var report=InitializationFailed;if(report!=null)report(ex);}}
    }
    void Post(object value) {
        if(dead || IsDisposed || web.IsDisposed || web.CoreWebView2==null)return;
        try{web.CoreWebView2.PostWebMessageAsJson(Json.Encode(value));}catch(InvalidOperationException){}
    }
    async void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e) {
        if(!dead)await transport.Receive(e.WebMessageAsJson,e.Source);
    }
    // Isolated verification reads the real window; production callers do not
    // receive a WebView/DevTools object and cannot bypass host selection checks.
    internal WebView2 CandidateWebView {get{return web;}}
}
}
