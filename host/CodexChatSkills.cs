using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PSAICanvas {
public sealed class ChatSkill {
    public string name {get;set;}
    public string path {get;set;}
    public string label {get;set;}
    public string description {get;set;}
    public string scope {get;set;}
}
public static class CodexChatSkills {
    public static ChatSkill[] Catalog(Dictionary<string,object> response) {
        var skills=new List<ChatSkill>();
        foreach(var group in Json.Array(response,"data").OfType<Dictionary<string,object>>())
            foreach(var value in Json.Array(group,"skills").OfType<Dictionary<string,object>>()) {
                string name=Json.Str(value,"name"),path=Json.Str(value,"path");
                if(!Json.Bool(value,"enabled") || name.Length==0 || path.Length==0 || !Path.IsPathRooted(path) || !File.Exists(path))continue;
                var ui=CodexRpc.GetObject(value,"interface")??new Dictionary<string,object>();
                skills.Add(new ChatSkill{name=name,path=path,label=Json.Str(ui,"displayName",name),description=Json.Str(ui,"shortDescription",Json.Str(value,"description")),scope=Json.Str(value,"scope")});
            }
        return skills.GroupBy(s=>s.path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).OrderBy(s=>s.label,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    public static ChatSkill[] Resolve(ChatSkill[] catalog,string selected,string text) {
        var chosen=new List<ChatSkill>();
        if(!string.IsNullOrEmpty(selected)) {
            var skill=catalog.FirstOrDefault(s=>s.path==selected);
            if(skill==null)throw new Exception("所选技能已不可用，请刷新技能列表后重新选择，或切回普通对话。");
            chosen.Add(skill);
        }
        foreach(Match match in Regex.Matches(text,@"(?<![\p{L}\p{N}_$])\$([\p{L}\p{N}_][\p{L}\p{N}_.:-]*)")) {
            string name=match.Groups[1].Value;
            var matches=catalog.Where(s=>s.name==name).ToArray();
            if(matches.Length>1 && !chosen.Any(s=>s.name==name))throw new Exception("存在同名技能，请先在技能列表中选择具体的一项："+name);
            if(matches.Length==1 && !chosen.Any(s=>s.path==matches[0].path))chosen.Add(matches[0]);
        }
        if(chosen.Count>4)throw new Exception("每条消息最多使用 4 个技能。");
        foreach(var skill in chosen)if(!File.Exists(skill.path))throw new Exception("技能文件已移动或删除，请刷新技能列表："+skill.name);
        return chosen.ToArray();
    }
}
}
