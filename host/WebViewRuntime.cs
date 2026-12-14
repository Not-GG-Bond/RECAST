using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace PSAICanvas {
// The Loader DLL does not contain a browser. All windows must use the same
// resolved runtime while keeping writable browser data outside Plug-ins.
public static class WebViewRuntime {
    public static string Resolve(string applicationFolder,Func<string,string> version) {
        string bundled=Path.Combine(Path.GetFullPath(applicationFolder),"WebView2Runtime");
        if(Directory.Exists(bundled)) {
            if(!File.Exists(Path.Combine(bundled,"msedgewebview2.exe")))throw new InvalidOperationException("插件内的 WebView2Runtime 不完整，请复制完整运行时目录。");
            string fixedVersion=version(bundled);
            if(string.IsNullOrWhiteSpace(fixedVersion))throw new InvalidOperationException("插件内的 WebView2 运行时不可用，请重新复制完整插件包。");
            return bundled;
        }
        try { if(!string.IsNullOrWhiteSpace(version(null)))return null; }
        catch(Exception error) {
            throw new InvalidOperationException("此电脑缺少 WebView2 运行时；当前插件包也未包含 WebView2Runtime，请使用包含运行时的完整插件包。",error);
        }
        throw new InvalidOperationException("此电脑缺少 WebView2 运行时；当前插件包也未包含 WebView2Runtime，请使用包含运行时的完整插件包。");
    }
    public static Task<CoreWebView2Environment> Create(string dataFolder) {
        string applicationFolder=AppDomain.CurrentDomain.BaseDirectory;
        string runtime=Resolve(applicationFolder,path=>CoreWebView2Environment.GetAvailableBrowserVersionString(path));
        string data=DataDirectory(applicationFolder,dataFolder);
        Directory.CreateDirectory(data);
        return CoreWebView2Environment.CreateAsync(runtime,data);
    }
    public static string DataDirectory(string applicationFolder,string dataFolder) {
        string data=Path.GetFullPath(dataFolder),install=Path.GetFullPath(applicationFolder).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        if((data+Path.DirectorySeparatorChar).StartsWith(install,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("浏览器数据目录必须位于可写的用户数据目录，不能写入插件安装目录。");
        return data;
    }
}
}
