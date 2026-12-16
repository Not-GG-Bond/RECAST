using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace PSAICanvas {
// The dockable panel is registered by Adobe's installer, never by UXP Developer Tools.
public static class PanelInstaller {
    // The UXP component is versioned when its own files change. A host-only
    // feature must not reinstall an unchanged panel while the user is working.
    public const string PanelVersion="1.2.2";
    public static string FindInstaller() {
        foreach(string root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86)}) {
            string path=Path.Combine(root,"Adobe","Adobe Desktop Common","RemoteComponents","UPI","UnifiedPluginInstallerAgent","UnifiedPluginInstallerAgent.exe");
            if(File.Exists(path))return path;
        }
        return "";
    }
    public static bool Registered(string info,string version) {
        try {
            var plugins=Json.Array(Json.Object(File.ReadAllText(info)),"plugins");
            return plugins.OfType<System.Collections.Generic.Dictionary<string,object>>().Any(p=>Json.Str(p,"pluginId")=="com.local.recast.properties" && Json.Str(p,"versionString")==version && Json.Str(p,"status")=="enabled");
        }catch{return false;}
    }
    public static async Task<string> Ensure(string package,string dataFolder) {
        string version=PanelVersion;
        string info=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),"Adobe","UXP","PluginsInfo","v1","PS.json");
        if(Registered(info,version))return "属性面板已注册 · 在 PS「增效工具 → RECAST 属性」打开";
        if(!File.Exists(package))return "属性面板包缺失，请复制完整 RECAST 文件夹";
        // A host-only hotfix can run against the already registered 1.1.9 panel.
        // Never start Adobe's installer with an older bundled CCX.
        if(Registered(info,"1.1.9"))using(var hash=SHA256.Create())using(var input=File.OpenRead(package)){
            if(BitConverter.ToString(hash.ComputeHash(input)).Replace("-","")=="D59110D313B5C149FC3AD8780F813D3CADCE97AEC333741BDA924DF8628A6A1C")return "已连接兼容的 RECAST 属性面板 1.1.9";
        }
        string installer=FindInstaller();
        if(installer.Length==0)return "此电脑缺少 Adobe 插件安装服务；安装 Creative Cloud 后重新打开 RECAST";
        using(var process=new Process {StartInfo=new ProcessStartInfo(installer,"/install \""+Path.GetFullPath(package)+"\"") {WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=true,RedirectStandardError=true}}) {
            process.Start();
            var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
            var wait=Task.Run(()=>process.WaitForExit(60000));
            if(!await wait)return "Adobe 仍在注册属性面板，稍后可重新检查";
            await Task.WhenAll(output,error);
            if(Registered(info,version))return "属性面板已自动注册 · 若菜单未刷新，请保存作品后重启 PS";
            return "Adobe 未启用对应版本的属性面板，可从完整插件包运行 Install-Properties.cmd 查看安装结果。";
        }
    }
}
}

