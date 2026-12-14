using System;
using System.IO;

namespace PSAICanvas {
public enum StartupMode { Bridge, WebView, Popup, Child, ChildLayered, Full }

// Startup isolation only. An absent/blank value is the production default. Call
// ValidateProfile before loading settings/results in every diagnostic mode.
//                 WebView Window Child Opacity Focus PS reads Install Paid Isolated
// bridge             -      -      -      -      -      -       -     -      +
// webview            +      -      -      -      -      -       -     -      +
// popup              +      +      -      -      -      -       -     -      +
// child              +      +      +      -      -      -       -     -      +
// child-layered      +      +      +      +      -      -       -     -      +
// full (explicit)    +      +      +      +      +      +       -     -      +
// full (default)     +      +      +      +      +      +       +     +      -
public sealed class StartupDiagnosticMode {
    public const string EnvironmentVariable="RECAST_STARTUP_MODE";
    public StartupMode Mode {get;private set;}
    public string Name {get;private set;}
    public string Source {get;private set;}
    public bool IsDiagnostic {get;private set;}
    StartupDiagnosticMode(StartupMode mode,string name,bool diagnostic=true){Mode=mode;Name=name;IsDiagnostic=diagnostic;Source=diagnostic?"explicit":"default";}
    public bool UseWebView {get{return Mode!=StartupMode.Bridge;}}
    public bool ShowWindow {get{return Mode!=StartupMode.Bridge && Mode!=StartupMode.WebView;}}
    public bool AttachAsChild {get{return Mode==StartupMode.Child || Mode==StartupMode.ChildLayered || Mode==StartupMode.Full;}}
    public bool UseOpacity {get{return Mode==StartupMode.ChildLayered || Mode==StartupMode.Full;}}
    public bool UseFocusGuard {get{return Mode==StartupMode.Full;}}
    public bool AllowPhotoshopReads {get{return Mode==StartupMode.Full;}}
    public bool AutoPanelInstall {get{return !IsDiagnostic;}}
    public bool AllowPaidRequests {get{return !IsDiagnostic;}}
    public bool RequiresIsolatedProfile {get{return IsDiagnostic;}}
    public static StartupDiagnosticMode FromEnvironment(){return Parse(Environment.GetEnvironmentVariable(EnvironmentVariable));}
    public static StartupDiagnosticMode Parse(string value){
        string name=(value??"").Trim().ToLowerInvariant();
        switch(name){
            case "":return new StartupDiagnosticMode(StartupMode.Full,"full",false);
            case "full":return new StartupDiagnosticMode(StartupMode.Full,"full");
            case "bridge":return new StartupDiagnosticMode(StartupMode.Bridge,"bridge");
            case "webview":return new StartupDiagnosticMode(StartupMode.WebView,"webview");
            case "popup":return new StartupDiagnosticMode(StartupMode.Popup,"popup");
            case "child":return new StartupDiagnosticMode(StartupMode.Child,"child");
            case "child-layered":return new StartupDiagnosticMode(StartupMode.ChildLayered,"child-layered");
            default:throw new ArgumentException("RECAST_STARTUP_MODE 请选择 bridge、webview、popup、child、child-layered 或 full。", "value");
        }
    }
    public void ValidateProfile(string configuredDataFolder,string userDataFolder){
        if(!RequiresIsolatedProfile)return;
        if(string.IsNullOrWhiteSpace(configuredDataFolder))throw new InvalidOperationException("启动诊断必须显式设置 RECAST_DATA_DIR，使用独立的测试配置目录。");
        if(string.IsNullOrWhiteSpace(userDataFolder))throw new ArgumentException("正式用户配置目录不能为空。", "userDataFolder");
        string diagnostic=CanonicalFolder(configuredDataFolder),production=CanonicalFolder(userDataFolder);
        if(diagnostic.Equals(production,StringComparison.OrdinalIgnoreCase) || diagnostic.StartsWith(production,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("启动诊断不能使用正式用户配置目录及其子目录，请设置独立的 RECAST_DATA_DIR。");
    }
    static string CanonicalFolder(string value){return Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;}
}
}
