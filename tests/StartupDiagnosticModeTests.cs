using System;
using System.IO;
using PSAICanvas;

class StartupDiagnosticModeTests {
    static int checks;
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;Console.WriteLine("PASS: "+message);}
    static void Rejected(Action action,string message){bool rejected=false;try{action();}catch(ArgumentException){rejected=true;}catch(InvalidOperationException){rejected=true;}Check(rejected,message);}
    static void CheckMode(string name,bool web,bool window,bool child,bool opacity,bool focus,bool reads,bool install,bool paid,bool isolated){
        var value=StartupDiagnosticMode.Parse(name);
        Check(value.Name==name && value.UseWebView==web && value.ShowWindow==window && value.AttachAsChild==child && value.UseOpacity==opacity && value.UseFocusGuard==focus && value.AllowPhotoshopReads==reads && value.AutoPanelInstall==install && value.AllowPaidRequests==paid && value.RequiresIsolatedProfile==isolated && value.IsDiagnostic==isolated,name+" matches the complete startup isolation table");
    }
    static void Main(){try{
        CheckMode("bridge",false,false,false,false,false,false,false,false,true);
        CheckMode("webview",true,false,false,false,false,false,false,false,true);
        CheckMode("popup",true,true,false,false,false,false,false,false,true);
        CheckMode("child",true,true,true,false,false,false,false,false,true);
        CheckMode("child-layered",true,true,true,true,false,false,false,false,true);
        CheckMode("full",true,true,true,true,true,true,false,false,true);
        foreach(string value in new[]{(string)null,"","  "}){
            var normal=StartupDiagnosticMode.Parse(value);
            Check(normal.Mode==StartupMode.Full && normal.Source=="default" && !normal.IsDiagnostic && !normal.RequiresIsolatedProfile && normal.UseWebView && normal.ShowWindow && normal.AttachAsChild && normal.UseOpacity && normal.UseFocusGuard && normal.AllowPhotoshopReads && normal.AutoPanelInstall && normal.AllowPaidRequests,"missing or blank mode preserves full production behavior");
        }
        Check(StartupDiagnosticMode.Parse("full").Source=="explicit","explicit full remains distinguishable from the production default");
        Check(StartupDiagnosticMode.Parse("  CHILD-LAYERED ").Mode==StartupMode.ChildLayered,"environment mode accepts surrounding whitespace and casing");
        Rejected(()=>StartupDiagnosticMode.Parse("children"),"an invalid mode is rejected instead of silently enabling production operations");
        string prior=Environment.GetEnvironmentVariable(StartupDiagnosticMode.EnvironmentVariable);
        try{
            Environment.SetEnvironmentVariable(StartupDiagnosticMode.EnvironmentVariable,"bridge");Check(StartupDiagnosticMode.FromEnvironment().Mode==StartupMode.Bridge,"mode reads PSAIFILL_STARTUP_MODE");
            Environment.SetEnvironmentVariable(StartupDiagnosticMode.EnvironmentVariable,"full");Check(StartupDiagnosticMode.FromEnvironment().IsDiagnostic && !StartupDiagnosticMode.FromEnvironment().AllowPaidRequests,"explicit full environment mode remains isolated and cannot send paid requests");
            Environment.SetEnvironmentVariable(StartupDiagnosticMode.EnvironmentVariable,null);Check(StartupDiagnosticMode.FromEnvironment().Mode==StartupMode.Full && !StartupDiagnosticMode.FromEnvironment().IsDiagnostic,"absent environment mode preserves the production default");
        }finally{Environment.SetEnvironmentVariable(StartupDiagnosticMode.EnvironmentVariable,prior);}
        string root=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"PSAIFill-diagnostic-mode-tests-"+Guid.NewGuid().ToString("N")));
        string production=Path.Combine(root,"PSAIFill"),isolated=Path.Combine(root,"PSAIFill-diagnostics");
        foreach(string name in new[]{"bridge","webview","popup","child","child-layered","full"}){
            var mode=StartupDiagnosticMode.Parse(name);
            Rejected(()=>mode.ValidateProfile(null,production),name+" rejects a missing explicit diagnostic profile");
            Rejected(()=>mode.ValidateProfile(" ",production),name+" rejects an empty diagnostic profile");
            Rejected(()=>mode.ValidateProfile(production,production),name+" refuses the production profile");
            Rejected(()=>mode.ValidateProfile(Path.Combine(production,"diagnostics"),production),name+" refuses a child of the production profile");
            Rejected(()=>mode.ValidateProfile(production.ToUpperInvariant()+Path.DirectorySeparatorChar,production),name+" compares normalized production paths without case sensitivity");
            Rejected(()=>mode.ValidateProfile(Path.Combine(production,"..","PSAIFill"),production),name+" resolves path traversal before testing profile isolation");
            mode.ValidateProfile(isolated,production);Check(true,name+" accepts an independent sibling profile without requiring filesystem changes");
        }
        StartupDiagnosticMode.Parse(null).ValidateProfile(null,null);Check(true,"production default does not add a new profile requirement");
        Check(!Directory.Exists(root),"parsing and validation do not create or change profile directories");
        Console.WriteLine("Completed "+checks+" startup diagnostic checks without Photoshop, WebView, or image API calls.");
    }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
