using System;
using System.IO;
using PSAICanvas;
class WebViewRuntimeTests {
    static int checks;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);checks++;}
    static void Main(string[] args){
        string root=Path.GetFullPath(args[0]),install=Path.Combine(root,"只读 PS Plug-ins","AI Fill");Directory.CreateDirectory(install);
        string user=Path.Combine(root,"用户 数据","webview");
        Check(WebViewRuntime.DataDirectory(install,user)==user,"Chinese and space-containing paths keep browser data outside installation");
        foreach(string path in new[]{install,Path.Combine(install,"webview"),Path.Combine(install,"child","..","webview")}){
            bool rejected=false;try{WebViewRuntime.DataDirectory(install,path);}catch(InvalidOperationException){rejected=true;}
            Check(rejected,"Installation subtree is rejected as writable browser data");
        }
        Check(WebViewRuntime.DataDirectory(install,install+"-user")==install+"-user","Prefix-sharing sibling directory is not mistaken for install subtree");
        int probes=0;
        Check(WebViewRuntime.Resolve(install,path=>{probes++;if(path!=null)throw new Exception("Unexpected fixed probe");return "test-installed";})==null && probes==1,"Installed runtime is resolved when no fixed runtime was bundled");
        bool absent=false;try{WebViewRuntime.Resolve(install,path=>{throw new FileNotFoundException("No installed runtime");});}catch(InvalidOperationException error){absent=error.Message.Contains("完整插件包");}
        Check(absent,"Machine without installed or bundled runtime gets an actionable dependency error");
        string fixedFolder=Path.Combine(install,"WebView2Runtime");Directory.CreateDirectory(fixedFolder);
        bool incomplete=false;probes=0;try{WebViewRuntime.Resolve(install,path=>{probes++;return "installed";});}catch(InvalidOperationException){incomplete=true;}
        Check(incomplete && probes==0,"Loader or folder alone does not masquerade as a complete browser runtime");
        File.WriteAllBytes(Path.Combine(fixedFolder,"msedgewebview2.exe"),new byte[0]);
        Check(WebViewRuntime.Resolve(install,path=>path==fixedFolder?"test-fixed":null)==fixedFolder,"Complete fixed-folder layout is explicitly passed to the browser version probe");
        bool invalid=false;try{WebViewRuntime.Resolve(install,path=>"");}catch(InvalidOperationException){invalid=true;}
        Check(invalid,"Unusable bundled runtime is not silently replaced with a development-machine installation");
        Check(!Directory.Exists(user),"Resolution and path validation never create browser data or launch a browser");
        Console.WriteLine("TOTAL "+checks+" PASS; mocked runtime-version probe only; no PS/UI/runtime launch.");
    }
}
