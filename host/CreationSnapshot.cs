using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace PSAICanvas {
// A turn owns its mutable working copy. Only changes since its last checkpoint
// are merged back; browsing/drafts and independently completed fills survive.
internal sealed class CreationSnapshot {
    public readonly CreationProject project,canonical;
    CreationScene checkpoint;
    readonly string sceneId;
    readonly long selectionRevision;
    readonly bool preserveSelection;
    static readonly string[] ViewFields={"selectedVersion","prompt","generationBasis","feedbackVersion","suggestions"};
    public CreationSnapshot(CreationProject canonical,string sceneId=null,bool preserveSelection=false){
        this.canonical=canonical;project=Copy(canonical);this.sceneId=sceneId??project.current;project.current=this.sceneId;
        this.preserveSelection=preserveSelection;
        selectionRevision=project.Scene.selectionRevision;checkpoint=Copy(project.Scene);
    }
    static T Copy<T>(T value){return Json.Serializer().Deserialize<T>(Json.Encode(value));}
    public bool CanAutoPresent {get{var scene=canonical.scenes.FirstOrDefault(s=>s.id==sceneId);return !preserveSelection && canonical.current==sceneId && scene!=null && scene.selectionRevision==selectionRevision;}}
    static bool Same(object a,object b){return Json.Encode(a)==Json.Encode(b);}
    static void Fields(object target,object working,object before,Func<string,bool> skip){
        foreach(var p in working.GetType().GetProperties(BindingFlags.Instance|BindingFlags.Public)){
            if(!p.CanWrite || skip(p.Name))continue;
            var value=p.GetValue(working,null);var prior=p.GetValue(before,null);
            if(Same(value,prior))continue;
            // A keystroke that arrived while an operation awaited is newer.
            if((p.Name=="draft" || p.Name=="draftImages") && !Same(p.GetValue(target,null),prior))continue;
            p.SetValue(target,Json.Serializer().Deserialize(Json.Encode(value),p.PropertyType),null);
        }
    }
    public void Commit(){
        var working=project.scenes.First(s=>s.id==sceneId);
        var target=canonical.scenes.FirstOrDefault(s=>s.id==sceneId);
        if(target==null)throw new Exception("原创作画面已不存在，未写入另一张画面。");
        bool browsed=preserveSelection || target.selectionRevision!=selectionRevision;
        Fields(target,working,checkpoint,n=>n=="versions" || n=="requests" || n=="selectionRevision" || (browsed && ViewFields.Contains(n)));
        foreach(var version in working.versions){
            var previous=checkpoint.versions.FirstOrDefault(v=>v.id==version.id);
            var saved=target.versions.FirstOrDefault(v=>v.id==version.id);
            if(saved==null){target.versions.Add(Copy(version));continue;}
            if(previous!=null)Fields(saved,version,previous,n=>false);
        }
        if(target.requests==null)target.requests=new List<CreationRequest>();
        foreach(var request in working.requests??new List<CreationRequest>()){
            var previous=(checkpoint.requests??new List<CreationRequest>()).FirstOrDefault(r=>r.id==request.id);
            var saved=target.requests.FirstOrDefault(r=>r.id==request.id);
            if(saved==null)target.requests.Add(Copy(request));
            else if(previous!=null)Fields(saved,request,previous,n=>false);
        }
        checkpoint=Copy(working);
    }
}
}
