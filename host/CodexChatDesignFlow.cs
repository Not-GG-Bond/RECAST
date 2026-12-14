using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PSAICanvas {
public sealed partial class CodexChatWindow {
    SplitContainer designflowSplit;
    WebView2 designflowWeb;
    Label designflowNotice;
    string designflowEndpoint;
    int designflowOriginalWidth;
    bool designflowLoading;
    FlowLayoutPanel designflowHeader;
    void ThemeDesignFlow(string theme){
        if(designflowSplit==null)return;bool light=theme=="light";
        designflowSplit.BackColor=light?Color.FromArgb(223,223,228):Color.FromArgb(58,58,63);
        if(designflowHeader==null)return;
        designflowHeader.BackColor=light?Color.FromArgb(253,253,251):Color.FromArgb(57,58,59);
        designflowNotice.ForeColor=light?Color.FromArgb(94,94,100):Color.FromArgb(190,190,196);
        foreach(Control c in designflowHeader.Controls){var button=c as PreviewButton;if(button!=null)button.Theme(light);}
    }
    void InitializeDesignFlowSplit(){
        designflowSplit=new SplitContainer{Dock=DockStyle.Fill,Orientation=Orientation.Vertical,SplitterWidth=6,Panel2Collapsed=true};
        designflowSplit.Panel1.Controls.Add(web);Controls.Add(designflowSplit);
    }
    async Task<object> ToggleDesignFlow(){
        if(designflowLoading)return new{visible=!designflowSplit.Panel2Collapsed};
        if(!designflowSplit.Panel2Collapsed){HideDesignFlow();return new{visible=false};}
        designflowLoading=true;
        try{
            string configured="";var settingsPath=Path.Combine(folder,"settings.json");
            if(File.Exists(settingsPath))configured=Json.Str(Json.Object(File.ReadAllText(settingsPath)),"designflowCli");
            var state=await Task.Run(()=>DesignFlow.ReadState(configured));
            if(shutdown || IsDisposed)return new{visible=false};
            if(!state.available)throw new Exception(state.message);
            designflowEndpoint=DesignFlow.Endpoint(state.endpoint);
            if(designflowWeb==null){
                var header=designflowHeader=new FlowLayoutPanel{Dock=DockStyle.Top,Height=48,WrapContents=false,Padding=new Padding(8,8,8,8)};
                var close=new PreviewButton{Text="收起画布",AccessibleName="收起 DesignFlow 画布",Width=86,Height=32,Margin=new Padding(0,0,4,0)};close.Click+=delegate{HideDesignFlow();};
                var reload=new PreviewButton{Text="刷新",AccessibleName="刷新 DesignFlow 画布",Width=54,Height=32,Margin=new Padding(0,0,8,0)};reload.Click+=delegate{if(designflowWeb.CoreWebView2!=null)designflowWeb.Reload();};
                designflowNotice=new Label{Text="DES · 官方画布",AutoEllipsis=true,AutoSize=false,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0)};
                header.Layout+=delegate{designflowNotice.Width=Math.Max(0,header.ClientSize.Width-header.Padding.Horizontal-152);};
                header.Controls.Add(close);header.Controls.Add(reload);header.Controls.Add(designflowNotice);
                ThemeDesignFlow(InterfacePreferences.GetTheme(folder));
                designflowWeb=new WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(30,30,30)};
                designflowSplit.Panel2.Controls.Add(designflowWeb);designflowSplit.Panel2.Controls.Add(header);
                // Separate profile and no RECAST host bridge. The official page uses
                // its own same-origin local-session handshake, never our chat secrets.
                var environment=await WebViewRuntime.Create(Path.Combine(folder,"designflow-webview"));
                if(shutdown || IsDisposed)return new{visible=false};
                await designflowWeb.EnsureCoreWebView2Async(environment);
                if(shutdown || IsDisposed)return new{visible=false};
                var core=designflowWeb.CoreWebView2;core.Settings.IsWebMessageEnabled=false;core.Settings.AreHostObjectsAllowed=false;core.Settings.AreDevToolsEnabled=false;
                core.NewWindowRequested+=delegate(object sender,CoreWebView2NewWindowRequestedEventArgs e){e.Handled=true;designflowNotice.Text="外部页面请在 DesignFlow 中打开。";};
                core.NavigationStarting+=delegate(object sender,CoreWebView2NavigationStartingEventArgs e){if(!AllowedDesignFlowNavigation(e.Uri,designflowEndpoint)){e.Cancel=true;designflowNotice.Text="已阻止离开本机 DesignFlow 页面。";}};
                core.NavigationCompleted+=delegate(object sender,CoreWebView2NavigationCompletedEventArgs e){designflowNotice.Text=e.IsSuccess?"DesignFlow · 画布内操作使用其自身设置":"DesignFlow 页面未连接，可刷新重试。";};
            }
            designflowOriginalWidth=Width;
            int available=Screen.FromRectangle(Bounds).WorkingArea.Width;
            // Suspend the plugin-owned split while changing its geometry, so
            // intermediate widths never paint or rearrange the chat draft.
            designflowSplit.SuspendLayout();
            Width=Math.Min(available,Math.Max(Width,1280));
            // Work on narrow displays too; minima must fit before expanding the split.
            int panelMinimum=Math.Min(320,Math.Max(120,(designflowSplit.ClientSize.Width-designflowSplit.SplitterWidth)/2));
            designflowSplit.Panel1MinSize=panelMinimum;designflowSplit.Panel2MinSize=panelMinimum;
            designflowSplit.Panel2Collapsed=false;
            designflowSplit.SplitterDistance=Math.Max(panelMinimum,Math.Min(designflowSplit.Width-panelMinimum-designflowSplit.SplitterWidth,designflowSplit.Width/2));
            designflowSplit.ResumeLayout(true);
            if(designflowWeb.Source==null || designflowWeb.Source.GetLeftPart(UriPartial.Authority)!=designflowEndpoint)designflowWeb.Source=new Uri(designflowEndpoint+"/local");
            Post(new{designflowCanvasVisible=true});return new{visible=true};
        }catch{
            if(designflowWeb!=null && designflowWeb.CoreWebView2==null){designflowWeb.Dispose();designflowWeb=null;designflowSplit.Panel2.Controls.Clear();}
            designflowSplit.Panel2Collapsed=true;throw;
        }finally{designflowSplit.ResumeLayout(true);designflowLoading=false;}
    }
    internal static bool AllowedDesignFlowNavigation(string url,string endpoint){
        Uri target,origin;return Uri.TryCreate(url,UriKind.Absolute,out target)&&Uri.TryCreate(endpoint,UriKind.Absolute,out origin)&&target.Scheme=="http"&&target.IsLoopback&&target.UserInfo.Length==0&&target.GetLeftPart(UriPartial.Authority)==origin.GetLeftPart(UriPartial.Authority);
    }
    void HideDesignFlow(){
        designflowSplit.SuspendLayout();
        designflowSplit.Panel2Collapsed=true;
        if(designflowOriginalWidth>=MinimumSize.Width)Width=designflowOriginalWidth;
        designflowSplit.ResumeLayout(true);
        Post(new{designflowCanvasVisible=false});
    }
}
}
