using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PSAICanvas {
public static class CustomSkills {
    const string FileName = "custom-skills.json";
    const int MaxSkills = 60;

    static string StorePath(string folder) {
        return Path.Combine(folder, FileName);
    }

    public static List<Dictionary<string, object>> Load(string folder) {
        var result = new List<Dictionary<string, object>>();
        string path = StorePath(folder);
        if (!File.Exists(path)) return result;
        try {
            var root = Json.Object(File.ReadAllText(path, Encoding.UTF8));
            foreach (var item in Json.Array(root, "skills").OfType<Dictionary<string, object>>()) {
                var clean = Sanitize(item);
                if (clean != null) result.Add(clean);
            }
        } catch { }
        return result;
    }

    public static Dictionary<string, object> Sanitize(IDictionary<string, object> raw) {
        if (raw == null) return null;
        string name = Json.Str(raw, "name").Trim();
        string prompt = Json.Str(raw, "prompt").Trim();
        if (name.Length == 0 || prompt.Length == 0) return null;
        if (name.Length > 40) name = name.Substring(0, 40);
        string desc = Json.Str(raw, "description").Trim();
        if (desc.Length > 120) desc = desc.Substring(0, 120);
        if (prompt.Length > 4000) prompt = prompt.Substring(0, 4000);
        string id = Json.Str(raw, "id").Trim();
        if (id.Length == 0 || id.Length > 48) id = "custom-" + Guid.NewGuid().ToString("N").Substring(0, 10);
        int count = 2;
        int parsed;
        if (int.TryParse(Json.Str(raw, "count", "2"), out parsed) && parsed >= 1 && parsed <= 4) count = parsed;
        return new Dictionary<string, object> {
            { "id", id },
            { "name", name },
            { "description", desc.Length > 0 ? desc : "自定义提示词技能" },
            { "prompt", prompt },
            { "count", count }
        };
    }

    public static void SaveAll(string folder, IList<Dictionary<string, object>> skills) {
        Directory.CreateDirectory(folder);
        string path = StorePath(folder);
        string temp = path + ".tmp";
        var payload = new Dictionary<string, object> {
            { "version", 1 },
            { "updatedAt", DateTime.Now.ToString("s") },
            { "skills", skills.Take(MaxSkills).ToArray() }
        };
        File.WriteAllText(temp, Json.Encode(payload), Encoding.UTF8);
        if (File.Exists(path)) File.Replace(temp, path, null);
        else File.Move(temp, path);
    }

    public static List<Dictionary<string, object>> Upsert(string folder, IDictionary<string, object> raw) {
        var clean = Sanitize(raw);
        if (clean == null) throw new Exception("请填写技能名称和提示词内容。");
        var list = Load(folder);
        string id = Json.Str(clean, "id");
        int idx = list.FindIndex(s => string.Equals(Json.Str(s, "id"), id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) list[idx] = clean;
        else {
            if (list.Count >= MaxSkills) throw new Exception("自定义技能数量已达上限（" + MaxSkills + " 个）。");
            list.Add(clean);
        }
        SaveAll(folder, list);
        return list;
    }

    public static List<Dictionary<string, object>> Delete(string folder, string id) {
        var list = Load(folder);
        list.RemoveAll(s => string.Equals(Json.Str(s, "id"), id ?? "", StringComparison.OrdinalIgnoreCase));
        SaveAll(folder, list);
        return list;
    }

    // Team preset bundle export — strictly excludes all API keys and secrets.
    public static Dictionary<string, object> ExportTeamBundle(string folder, IDictionary<string, object> settings) {
        return new Dictionary<string, object> {
            { "format", "recast-team-bundle-v1" },
            { "exportedAt", DateTime.Now.ToString("s") },
            { "version", BuildInfo.Version },
            { "baseUrl", Json.Str(settings, "baseUrl", ModelCatalog.DefaultBaseUrl) },
            { "imageModel", Json.Str(settings, "imageModel", ModelCatalog.DefaultModel) },
            { "imageProtocol", Json.Str(settings, "imageProtocol", "gemini") },
            { "resolution", Json.Str(settings, "resolution", "auto") },
            { "customSkills", Load(folder).ToArray() }
        };
    }

    public static Dictionary<string, object> ImportTeamBundle(string folder, string bundleJson, IDictionary<string, object> settings) {
        if (string.IsNullOrWhiteSpace(bundleJson) || bundleJson.Length > 512 * 1024)
            throw new Exception("团队配置内容为空或过大。");
        var root = Json.Object(bundleJson);
        if (Json.Str(root, "format") != "recast-team-bundle-v1")
            throw new Exception("不是有效的 RECAST 团队配置包（缺少 recast-team-bundle-v1 标识）。");
        var existing = Load(folder);
        int added = 0, updated = 0;
        foreach (var raw in Json.Array(root, "customSkills").OfType<Dictionary<string, object>>()) {
            var clean = Sanitize(raw);
            if (clean == null) continue;
            string id = Json.Str(clean, "id");
            int idx = existing.FindIndex(s => string.Equals(Json.Str(s, "id"), id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) { existing[idx] = clean; updated++; }
            else if (existing.Count < MaxSkills) { existing.Add(clean); added++; }
        }
        SaveAll(folder, existing);
        bool updatedEndpoint = false;
        string url = Json.Str(root, "baseUrl").Trim();
        if (url.Length > 0) {
            try {
                ApiClient.ValidateUrl(url);
                settings["baseUrl"] = url;
                updatedEndpoint = true;
            } catch { }
        }
        string model = Json.Str(root, "imageModel").Trim();
        if (model.Length > 0) settings["imageModel"] = model;
        string proto = Json.Str(root, "imageProtocol").Trim();
        if (proto == "gemini" || proto == "openai") settings["imageProtocol"] = proto;
        return new Dictionary<string, object> {
            { "addedSkills", added },
            { "updatedSkills", updated },
            { "totalSkills", existing.Count },
            { "updatedEndpoint", updatedEndpoint },
            { "skills", existing.ToArray() }
        };
    }
}
}
