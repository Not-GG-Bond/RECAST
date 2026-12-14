using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PSAICanvas {
public sealed class CreationMemoryEntry {
    public string role {get;set;} public string text {get;set;} public string version {get;set;}
    public CreationSuggestionSelection acceptedSuggestion {get;set;}
}
public sealed class CreationStage {
    public string version {get;set;} public string text {get;set;} public int through {get;set;}
}
// Summaries reduce assistant history only. User requirements are verbatim,
// ordered and scoped; no regex or model is allowed to promote them to project rules.
public sealed class CreationMemory {
    public List<CreationMemoryEntry> entries {get;set;}
    public List<CreationStage> stages {get;set;}
    public CreationMemory(){entries=new List<CreationMemoryEntry>();stages=new List<CreationStage>();}
    public static CreationMemory FromHistory(List<string> history){
        var memory=new CreationMemory();
        foreach(string raw in history??new List<string>()){
            int split=raw.IndexOf('：');memory.Add(split<0?"历史":raw.Substring(0,split),split<0?raw:raw.Substring(split+1),"");
        }
        return memory;
    }
    public void Add(string role,string text,string version,CreationSuggestionSelection acceptedSuggestion=null){entries.Add(new CreationMemoryEntry{role=role,text=text??"",version=version??"",acceptedSuggestion=acceptedSuggestion});}
    public void SetStage(string version,string text){
        // Missing/malformed optional metadata never discards history.
        if(string.IsNullOrWhiteSpace(text) || text.Length>12000)return;
        version=version??"";var stage=stages.FirstOrDefault(x=>x.version==version);
        if(stage==null){stage=new CreationStage{version=version};stages.Add(stage);}
        stage.text=text;stage.through=entries.Count;
    }
    HashSet<string> Lineage(CreationScene scene){
        string current=scene.selectedVersion??"";var lineage=new HashSet<string>{"",current};string parent=current;
        while(parent.Length>0){var v=scene.versions.FirstOrDefault(x=>x.id==parent);if(v==null || string.IsNullOrEmpty(v.parentVersion) || !lineage.Add(v.parentVersion))break;parent=v.parentVersion;}
        return lineage;
    }
    // Structured user text only, in original chronological order. The same
    // ancestry filter governs planning and color intent; sibling discussions,
    // assistant replies and optional summaries cannot authorize recoloring.
    public string[] UserRequests(CreationScene scene){
        var lineage=Lineage(scene);
        return entries.Where(e=>e.role=="你" && lineage.Contains(e.version??""))
            .SelectMany(e=>AcceptedDirections(e,scene).Concat(new[]{e.text??""})).ToArray();
    }
    static string[] AcceptedDirections(CreationMemoryEntry entry,CreationScene scene){
        var choice=entry.acceptedSuggestion;
        return choice!=null && choice.Matches(scene.id,entry.version)?choice.texts:new string[0];
    }
    public string Context(CreationScene scene){
        string current=scene.selectedVersion??"";var lineage=Lineage(scene);
        var stage=stages.FirstOrDefault(x=>x.version==current);
        var b=new StringBuilder("本画面要求原文（按先后顺序；后续明确撤销/改写优先。局部要求不跨画面，版本标注必须遵守）：\n");
        for(int i=0;i<entries.Count;i++){var e=entries[i];if(e.role=="你" && lineage.Contains(e.version??"")){
            foreach(string direction in AcceptedDirections(e,scene))b.AppendLine("本条用户明确采纳的编号方向（选择时快照）："+direction);
            b.Append('[').Append(i+1).Append(" · ").Append(string.IsNullOrEmpty(e.version)?"本画面初始":e.version).Append("] ").AppendLine(e.text);
        }}
        if(stage!=null)b.Append("阶段摘要（辅助，不能覆盖上面原文；仅本版本）：\n").AppendLine(stage.text);
        b.AppendLine("尚未归纳的讨论（仅当前修改分支）：");
        int from=stage==null?0:Math.Min(entries.Count,Math.Max(0,stage.through));
        for(int i=from;i<entries.Count;i++){var e=entries[i];if(lineage.Contains(e.version??""))b.Append(e.role).Append("：").AppendLine(e.text);}
        // Never silently slice the middle of requirements. Very large input
        // needs explicit action rather than pretending every condition was sent.
        if(b.Length>180000)throw new Exception("本画面的要求超过安全上下文容量，未删掉中段后继续。请把长期要求整理到项目规范，或开始下一张。");
        return b.ToString();
    }
}
}
