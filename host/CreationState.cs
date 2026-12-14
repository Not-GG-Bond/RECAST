using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PSAICanvas {
public sealed class CreationVersion {
    public string id {get;set;}
    public string image {get;set;}
    public bool filled {get;set;}
    public bool unavailable {get;set;}
    public string availabilityMessage {get;set;}
    public string feedback {get;set;}
    public string parentVersion {get;set;}
    public string prompt {get;set;}
    public string captureFile {get;set;}
    public string[] suggestions {get;set;}
    public string draft {get;set;}
    public string pendingPrompt {get;set;}
    public bool pendingPlan {get;set;}
    public object[] draftImages {get;set;}
}
public sealed class CreationScene {
    public string id {get;set;}
    public int number {get;set;}
    public string captureFile {get;set;}
    public string visualFile {get;set;}
    public string visualStatus {get;set;}
    public string draft {get;set;}
    public object[] draftImages {get;set;}
    public List<CreationRequest> requests {get;set;}
    public string referenceKind {get;set;}
    public string targetName {get;set;}
    public string prompt {get;set;}
    public string generationBasis {get;set;}
    public string selectedVersion {get;set;}
    public long selectionRevision {get;set;}
    public string feedbackVersion {get;set;}
    public string[] suggestions {get;set;}
    public List<CreationVersion> versions {get;set;}
    public List<string> context {get;set;}
    public CreationMemory memory {get;set;}
    public object[] references {get;set;}
    public CreationScene(){id=Guid.NewGuid().ToString("N");versions=new List<CreationVersion>();context=new List<string>();references=new object[0];suggestions=new string[0];requests=new List<CreationRequest>();}
}
// Creation state is separate from chat.json. Old threads/messages stay intact.
// Scene IDs, immutable captures and result IDs are the authority, never UI text.
public sealed class CreationProject {
    public string rules {get;set;}
    public string current {get;set;}
    public List<CreationScene> scenes {get;set;}
    public CreationProject(){rules="";scenes=new List<CreationScene>();Next();}
    public CreationScene Scene {get{return scenes.First(s=>s.id==current);}}
    public void Next(){var scene=new CreationScene{number=scenes.Count+1};scenes.Add(scene);current=scene.id;}
    public string Context(){return "项目规范（仅用户明确保存，模型不得将局部意见提升为规范）：\n"+rules+"\n当前画面："+Scene.number+"；版本："+Scene.selectedVersion+"\n本画面当前方案（延续修改的依据）：\n"+Scene.prompt+"\n"+Memory.Context(Scene)+"\n当前编号建议（仅属于版本"+Scene.feedbackVersion+"）：\n"+string.Join("\n",Scene.suggestions.Select((v,i)=>(i+1)+"："+v));}
    CreationMemory Memory {get{if(Scene.memory==null)Scene.memory=CreationMemory.FromHistory(Scene.context);return Scene.memory;}}
    public string ColorIntentUserRequest(string instruction){return ColorIntentUserRequest(instruction,AcceptSuggestion(instruction));}
    public string ColorIntentUserRequest(string instruction,CreationSuggestionSelection accepted){
        string[] directions=accepted!=null && accepted.Matches(Scene.id,Scene.selectedVersion)?accepted.texts:new string[0];
        return (rules??"")+"\n"+string.Join("\n",Memory.UserRequests(Scene))+"\n"+string.Join("\n",directions)+"\n"+(instruction??"");
    }
    public void RememberStage(string summary){Memory.SetStage(Scene.selectedVersion,summary);}
    public void SetPlan(string prompt){Scene.prompt=prompt;var v=Scene.versions.FirstOrDefault(x=>x.id==Scene.selectedVersion);if(v!=null){v.pendingPrompt=prompt;v.pendingPlan=true;}}
    public string Draft {get{var v=Scene.versions.FirstOrDefault(x=>x.id==Scene.selectedVersion);return (v==null?Scene.draft:v.draft)??"";}set{var v=Scene.versions.FirstOrDefault(x=>x.id==Scene.selectedVersion);if(v==null)Scene.draft=value;else v.draft=value;}}
    public object[] DraftImages {get{var v=Scene.versions.FirstOrDefault(x=>x.id==Scene.selectedVersion);return (v==null?Scene.draftImages:v.draftImages)??new object[0];}set{var v=Scene.versions.FirstOrDefault(x=>x.id==Scene.selectedVersion);if(v==null)Scene.draftImages=value;else v.draftImages=value;}}
    public void Remember(string role,string text){var memory=Memory;Scene.context.Add(role+"："+text);memory.Add(role,text,Scene.selectedVersion);}
    public void RememberUserRequest(string text,CreationSuggestionSelection accepted){
        if(accepted!=null && !accepted.Matches(Scene.id,Scene.selectedVersion))throw new Exception("所选建议不属于本次画面和版本，未沿用其它版本的方向。");
        var memory=Memory;Scene.context.Add("你："+text);memory.Add("你",text,Scene.selectedVersion,accepted);
    }
    public static bool IsNext(string text){return Regex.IsMatch(text.Trim(),@"^(?:(?:开始|继续|换|新建)(?:做|制作)?)?下一(张|个画面)[。！!\s]*$");}
    public static bool IsGenerate(string text){return Intent(text).generate;}
    public static bool IsSuggestionChoice(string text){return Regex.IsMatch(NormalizeSuggestion(text),@"^(?:请\s*)?(?:按\s*[1-9]\d*|结合\s*[1-9]\d*)");}
    public static string NormalizeSuggestion(string text){
        string value=(text??"").Trim();
        return Regex.IsMatch(value,@"^[1-9]\d*$")?"按"+value+"改":value;
    }
    public static CreationIntent Intent(string text){
        text=(text??"").Trim().TrimEnd('。','！','!');
        var intent=new CreationIntent();
        // Questions, quoted wording and negative/discussion language never spend credits.
        if(Regex.IsMatch(text,@"[？?]|不要|别|先不|暂不|不生|不生成|不用生成|如何|怎么|能否|是否|可以吗|讨论|先聊|建议|假如|如果|比如|例如|[“”「」]") || Regex.IsMatch(text,@"(吗|么)$"))return intent;
        intent.autoFill=Regex.IsMatch(text,@"(并且|并)?自动回填(PS)?$",RegexOptions.IgnoreCase);
        text=Regex.Replace(text,@"[，,\s]*(并且|并)?自动回填(PS)?$","",RegexOptions.IgnoreCase).Trim();
        text=Regex.Replace(text,@"^(请|麻烦)\s*","");
        string number=@"(?:[1-9]\d*|一|二|两|三|四|五|六|七|八|九|十)";
        string suggestions=@"(?:按|结合)\s*[1-9]\d*(?:\s*(?:和|、|与|及|\+)\s*[1-9]\d*)*";
        intent.generate=Regex.IsMatch(text,@"^(?:开始生成|确认生成|开始出图|出图|生成)(?:图片)?(?:\s*"+number+@"\s*张)?$")
            || Regex.IsMatch(text,@"^(?:就)?按(?:这个|当前方案|已讨论的方向|确认的方案)(?:做|生成|出图)(?:\s*"+number+@"\s*张)?$")
            // A suggestion number or "按2改" chooses a direction. Only an
            // explicit generation word (or the Generate button) spends credits.
            || Regex.IsMatch(text,"^"+suggestions+@"\s*(?:生成|出图)(?:\s*"+number+@"\s*张)?$");
        if(!intent.generate)return intent;
        var count=Regex.Match(text,"("+number+@")\s*张$");
        if(count.Success){int value;string n=count.Groups[1].Value;if(!int.TryParse(n,out value)){value=n=="一"?1:n=="二"||n=="两"?2:n=="三"?3:n=="四"?4:5;}if(value<1||value>4)throw new Exception("一次可生成1至4张，请明确选择张数。");intent.count=value;}
        return intent;
    }
    public void SelectVersion(string id){
        var version=Scene.versions.First(v=>v.id==id);Scene.selectedVersion=id;
        Scene.generationBasis="version";
        Scene.prompt=version.pendingPlan?version.pendingPrompt??"":version.prompt??"";
        Scene.feedbackVersion=string.IsNullOrEmpty(version.feedback)?"":id;
        Scene.suggestions=version.suggestions??new string[0];
    }
    static Match SuggestionPrefix(string text){return Regex.Match(NormalizeSuggestion(text),@"^(?:请\s*)?(?:按|结合)\s*[1-9]\d*(?:\s*(?:和|、|与|及|\+)\s*[1-9]\d*)*");}
    public CreationSuggestionSelection AcceptSuggestion(string text){
        string value=NormalizeSuggestion(text);var prefix=SuggestionPrefix(value);
        if(!prefix.Success || Regex.IsMatch(value,@"[？?]|可以吗|怎么样|如何|能否|是否|要不要|假如|如果|[“”「」]|(?:吗|么)[。！!\s]*$"))return null;
        string suffix=value.Substring(prefix.Length).TrimStart();
        if(!Regex.IsMatch(suffix,@"^(?:[。！!\s]*$|(?:的建议)?\s*(?:改|调整|修改|生成|出图|执行|做|优化))"))return null;
        ValidateSuggestion(value);
        var numbers=Regex.Matches(prefix.Value,@"[1-9]\d*").Cast<Match>().Select(m=>int.Parse(m.Value)).Distinct().ToArray();
        return new CreationSuggestionSelection{sceneId=Scene.id,versionId=Scene.selectedVersion,feedbackVersion=Scene.feedbackVersion,numbers=numbers,texts=numbers.Select(n=>Scene.suggestions[n-1]).ToArray()};
    }
    public void ValidateSuggestion(string text){
        var prefix=SuggestionPrefix(text);
        if(!prefix.Success)return;
        if(Scene.feedbackVersion!=Scene.selectedVersion || string.IsNullOrEmpty(Scene.feedbackVersion) || Scene.suggestions.Length==0)throw new Exception("这张画面还没有当前版本的编号建议。请先选择结果并回填，再使用编号修改。");
        foreach(Match number in Regex.Matches(prefix.Value,@"[1-9]\d*"))if(int.Parse(number.Value)>Scene.suggestions.Length)throw new Exception("当前画面没有第"+number.Value+"条建议。");
    }
}
public sealed class CreationSuggestionSelection {
    public string sceneId {get;set;} public string versionId {get;set;} public string feedbackVersion {get;set;}
    public int[] numbers {get;set;} public string[] texts {get;set;}
    public bool Matches(string scene,string version){return sceneId==scene && !string.IsNullOrEmpty(versionId) && versionId==version && feedbackVersion==versionId && numbers!=null && texts!=null && numbers.Length>0 && numbers.Length==texts.Length && numbers.All(n=>n>0) && texts.All(t=>!string.IsNullOrWhiteSpace(t));}
}
public sealed class CreationRequest {public string id {get;set;} public string text {get;set;} public string sceneId {get;set;} public string versionId {get;set;} public string phase {get;set;} public string error {get;set;} public string visualFile {get;set;} public string captureFile {get;set;} public string updatedAt {get;set;} public string[] suggestions {get;set;} public string feedbackVersion {get;set;} public CreationSuggestionSelection acceptedSuggestion {get;set;} public int expectedCount {get;set;} public object recovery {get;set;} }
public sealed class CreationIntent {public bool generate;public bool autoFill;public int? count;}
public sealed class CreationStore {
    readonly string directory;
    sealed class ProgressEntry {public long stamp,length;public object value;}
    readonly Dictionary<string,ProgressEntry> progress=new Dictionary<string,ProgressEntry>();
    public CreationStore(string folder){directory=Path.Combine(folder,"creation");Directory.CreateDirectory(directory);}
    string PathFor(string key){if(!Regex.IsMatch(key??"",@"\A[a-zA-Z0-9-]{1,128}\z"))throw new Exception("创作记录编号无效。");return Path.Combine(directory,key+".json");}
    public CreationProject Load(string conversation){string path=PathFor(conversation);if(!File.Exists(path))return new CreationProject();var project=Json.Serializer().Deserialize<CreationProject>(File.ReadAllText(path,Encoding.UTF8));if(project==null || project.scenes==null || !project.scenes.Any(s=>s.id==project.current))throw new Exception("创作记录无法读取，未覆盖原记录。");return project;}
    public static object Summary(CreationProject project){var scene=project.scenes.FirstOrDefault(s=>s.id==project.current);return scene==null?null:new{number=scene.number,versions=scene.versions==null?0:scene.versions.Count};}
    // Navigation reads saved metadata only; legacy chats must not gain invented scenes.
    public object Progress(string key){
        try{string path=PathFor(key);var file=new FileInfo(path);if(!file.Exists)return null;
            ProgressEntry entry;if(progress.TryGetValue(key,out entry)&&entry.stamp==file.LastWriteTimeUtc.Ticks&&entry.length==file.Length)return entry.value;
            object value=Summary(Load(key));progress[key]=new ProgressEntry{stamp=file.LastWriteTimeUtc.Ticks,length=file.Length,value=value};return value;
        }catch(Exception){return null;} // Unreadable summaries never replace or modify saved records.
    }
    public void Save(string key,object value){string path=PathFor(key),tmp=path+".tmp";File.WriteAllText(tmp,Json.Encode(value),new UTF8Encoding(false));Json.CommitFile(tmp,path);progress.Remove(key);}
    public Dictionary<string,object> Capture(string key){string path=PathFor(key);if(!File.Exists(path))throw new Exception("请先引用这张画面的PS目标。");return Json.Object(File.ReadAllText(path,Encoding.UTF8));}
}
}
