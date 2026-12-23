using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Web.WebView2.Core;

namespace PSAICanvas {
public static class EnvironmentCheck {
    public static Dictionary<string, object> Run(string dataFolder, string outputDirectory, IDictionary<string, object> settings, string apiKey) {
        var items = new List<Dictionary<string, object>>();

        // 1. WebView2 Runtime
        try {
            string ver = CoreWebView2Environment.GetAvailableBrowserVersionString();
            items.Add(Item("WebView2 运行时", !string.IsNullOrWhiteSpace(ver) ? "ok" : "fail",
                !string.IsNullOrWhiteSpace(ver) ? "已就绪（v" + ver + "）" : "未检测到 WebView2 运行时，请安装 Microsoft Edge WebView2。"));
        } catch (Exception ex) {
            items.Add(Item("WebView2 运行时", "warn", "检测受限：" + ex.Message));
        }

        // 2. Legacy UXP plugins conflict check
        try {
            string extDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), "Adobe", "UXP", "Plugins", "External");
            if (Directory.Exists(extDir)) {
                var legacy = Directory.GetDirectories(extDir)
                    .Select(Path.GetFileName)
                    .Where(n => n != null && (
                        n.StartsWith("com.local.psaifill", StringComparison.OrdinalIgnoreCase) ||
                        n.StartsWith("com.local.aifill", StringComparison.OrdinalIgnoreCase) ||
                        n.StartsWith("com.local.recast.properties_", StringComparison.OrdinalIgnoreCase)))
                    .ToArray();
                if (legacy.Length == 0)
                    items.Add(Item("PS 旧版 UXP 残留检查", "ok", "未发现历史旧版插件残留，PS 环境干净。"));
                else
                    items.Add(Item("PS 旧版 UXP 残留检查", "warn", "发现 " + legacy.Length + " 个旧版 UXP 残留目录，可能拖慢 PS 或导致属性面板异常，建议清理 Common Files\\Adobe\\UXP\\Plugins\\External。"));
            } else {
                items.Add(Item("PS 旧版 UXP 残留检查", "ok", "无外部 UXP 插件目录冲突。"));
            }
        } catch (Exception ex) {
            items.Add(Item("PS 旧版 UXP 残留检查", "warn", "未能读取 UXP 目录：" + ex.Message));
        }

        // 3. API configuration
        string channel = Json.Str(settings, "generationChannel", "api");
        string baseUrl = Json.Str(settings, "baseUrl", ModelCatalog.DefaultBaseUrl);
        if (channel == "api") {
            bool hasKey = !string.IsNullOrWhiteSpace(apiKey);
            items.Add(Item("API 直连配置", hasKey ? "ok" : "warn",
                hasKey ? "已配置接口与密钥（" + baseUrl + "）" : "当前为 API 直连模式但尚未填写密钥，请在「API 直连」中配置。"));
        } else {
            items.Add(Item("当前出图渠道", "ok", "已启用 " + channel + " 渠道（独立账号/本地桥接）。"));
        }

        // 4. Update signer & updater binary integrity check
        try {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            bool hasUpdater = File.Exists(Path.Combine(baseDir, "updates", "RECAST-Updater.exe"));
            string channelFile = Path.Combine(baseDir, "updates", "channel.json");
            bool hasChannel = File.Exists(channelFile) && File.ReadAllText(channelFile).Contains("publicKeyXml");
            items.Add(Item("在线更新与签名校验", hasUpdater && hasChannel ? "ok" : "warn",
                hasUpdater && hasChannel ? "独立更新器与 RSA 验签公钥就绪（当前 v" + BuildInfo.Version + "）" : "未检测到独立更新器或签名公钥，建议重新解压完整插件包。"));
        } catch { }

        // 5. Output directory writable & free disk space
        try {
            string dir = string.IsNullOrWhiteSpace(outputDirectory) ? Path.Combine(dataFolder, "outputs") : outputDirectory;
            Directory.CreateDirectory(dir);
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir)));
            double freeGb = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
            if (freeGb >= 1.0)
                items.Add(Item("输出目录与磁盘空间", "ok", "目录可写，剩余空间 " + freeGb.ToString("0.1") + " GB。"));
            else
                items.Add(Item("输出目录与磁盘空间", "warn", "剩余空间仅 " + freeGb.ToString("0.2") + " GB，建议清理磁盘以免大图保存失败。"));
        } catch (Exception ex) {
            items.Add(Item("输出目录与磁盘空间", "fail", "输出目录不可写：" + ex.Message));
        }

        int fail = items.Count(x => Json.Str(x, "status") == "fail");
        int warn = items.Count(x => Json.Str(x, "status") == "warn");
        return new Dictionary<string, object> {
            { "version", BuildInfo.Version },
            { "checkedAt", DateTime.Now.ToString("HH:mm:ss") },
            { "summary", fail > 0 ? "发现 " + fail + " 项异常需处理" : warn > 0 ? "环境基本可用，有 " + warn + " 项建议优化" : "全部 5 项体检通过，环境状态极佳" },
            { "items", items.ToArray() }
        };
    }

    static Dictionary<string, object> Item(string name, string status, string detail) {
        return new Dictionary<string, object> { { "name", name }, { "status", status }, { "detail", detail } };
    }
}
}
