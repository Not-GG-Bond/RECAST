using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PSAICanvas {
public sealed partial class CodexChatSession {
    // null preserves the existing full menu until the user first customizes it.
    string[] includedSkillPaths;
    void LoadSkillMenu(){
        string path=Path.Combine(folder,"chat-skills.json");if(!File.Exists(path))return;
        try{
            var saved=Json.Object(File.ReadAllText(path,Encoding.UTF8));
            if(saved==null || !saved.ContainsKey("includedPaths"))throw new InvalidDataException();
            includedSkillPaths=Json.Array(saved,"includedPaths").OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }catch(InvalidDataException){status="技能菜单设置无法读取；暂时显示全部技能。";}
        catch(IOException){status="技能菜单设置无法读取；暂时显示全部技能。";}
        catch(UnauthorizedAccessException){status="技能菜单设置无法读取；暂时显示全部技能。";}
        catch(ArgumentException){status="技能菜单设置无法读取；暂时显示全部技能。";}
        catch(InvalidOperationException){status="技能菜单设置无法读取；暂时显示全部技能。";}
    }
    bool SkillIncluded(string path){return includedSkillPaths==null || includedSkillPaths.Contains(path,StringComparer.OrdinalIgnoreCase);}
    ChatSkill[] MenuSkills(){return skills.Where(skill=>SkillIncluded(skill.path)).ToArray();}
    void NormalizeMenuSelection(){if(selectedSkill.Length>0 && !SkillIncluded(selectedSkill))selectedSkill="";}
    public void SetSkillVisibility(string path,bool included,bool all=false){
        if(busy)throw new Exception("请在当前回复结束后管理技能。");
        if(!connected || skillsStale || skillsLoading!=null)throw new Exception("请先连接并刷新技能列表。");
        if(!all && !skills.Any(skill=>string.Equals(skill.path,path,StringComparison.OrdinalIgnoreCase)))throw new Exception("技能不可用，请刷新后重新选择。");
        var next=new HashSet<string>(includedSkillPaths??skills.Select(skill=>skill.path),StringComparer.OrdinalIgnoreCase);
        if(all){if(included)next.UnionWith(skills.Select(skill=>skill.path));else next.Clear();}
        else if(included)next.Add(path);else next.Remove(path);
        var saved=next.OrderBy(value=>value,StringComparer.OrdinalIgnoreCase).ToArray();
        // Publish only after the atomic preference write succeeds.
        WriteJson(Path.Combine(folder,"chat-skills.json"),new{version=1,includedPaths=saved});
        includedSkillPaths=saved;NormalizeMenuSelection();Save();Update();
    }
}
}
