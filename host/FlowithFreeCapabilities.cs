using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PSAICanvas {
// Read-only, account/count scoped discovery. Network calls run outside locks and
// publish each confirmed model so opening the picker never waits for the catalog.
public static class FlowithFreeCapabilities {
    static readonly object gate=new object();
    static readonly Dictionary<string,Entry> cache=new Dictionary<string,Entry>();
    static readonly HashSet<string> running=new HashSet<string>();
    sealed class Entry {
        public DateTime expires;
        public HashSet<string> models=new HashSet<string>(StringComparer.Ordinal);
        public HashSet<string> refreshModels;
        public string checkedAt;
        public string error;
        public bool checking;
    }
    public static object Read(string account,int count,string priorityModel=null) {
        if(String.IsNullOrWhiteSpace(account))throw new Exception("请先连接已绑定的 Flowith 账号。");
        count=GenerationBatch.Count(count.ToString());string key=account+":"+count;Entry entry;
        lock(gate){
            if(!cache.TryGetValue(key,out entry)){
                entry=new Entry{checking=true,refreshModels=new HashSet<string>(StringComparer.Ordinal)};
                cache[key]=entry;
            }
            // Keep the last confirmed set visible while an expired entry refreshes.
            // Clearing it here made the picker lose its badges during every refresh,
            // even though the previous account/count result was still useful.
            if(entry.expires<=DateTime.UtcNow && !entry.checking){
                entry.checking=true;
                entry.error=null;
                entry.refreshModels=new HashSet<string>(StringComparer.Ordinal);
            }
            if(entry.checking && running.Add(key))Task.Run(()=>Refresh(key,account,count,priorityModel));
            return new {models=entry.models.ToArray(),checkedAt=entry.checkedAt,error=entry.error,count=count,checking=entry.checking};
        }
    }
    static void Refresh(string key,string account,int count,string priorityModel){
        try {
            var state=FlowithCowork.ReadState(account);
            if(!state.loggedIn || state.userId!=account)throw new Exception("Flowith 账号连接已变化。");
            var models=(state.models??new FlowithModelInfo[0]).Where(m=>m.supportsSizing).ToList();
            bool priorityFound=!String.IsNullOrWhiteSpace(priorityModel)&&models.Any(m=>m.id==priorityModel);
            if(priorityFound)models=models.OrderBy(m=>m.id==priorityModel?0:1).ToList();
            // Check the selected model first so its badge can appear quickly.
            if(priorityFound&&models.Count>0)CheckOne(key,models[0],count,account);
            var rest=(priorityFound?models.Skip(1):models).ToArray();
            // The remaining probes are independent CLI reads. A small bounded
            // fan-out prevents one slow model from holding up the whole picker.
            Parallel.ForEach(rest,new ParallelOptions{MaxDegreeOfParallelism=3},model=>CheckOne(key,model,count,account));
            lock(gate){
                Entry entry;
                if(cache.TryGetValue(key,out entry)){
                    entry.models=new HashSet<string>(entry.refreshModels??new HashSet<string>(),StringComparer.Ordinal);
                    entry.refreshModels=null;
                    entry.error=null;
                    entry.checkedAt=DateTime.UtcNow.ToString("o");
                    entry.expires=DateTime.UtcNow.AddMinutes(5);
                }
            }
        }catch(Exception ex){
            lock(gate){
                Entry entry;
                if(cache.TryGetValue(key,out entry)){
                    // Keep the previous confirmed set visible, but do not stamp
                    // a failed refresh as a fresh successful entitlement check.
                    entry.refreshModels=null;
                    entry.error=String.IsNullOrWhiteSpace(ex.Message)?"免费资格读取失败。":ex.Message;
                    entry.expires=DateTime.UtcNow.AddSeconds(20);
                }
            }
        }finally{
            lock(gate){
                Entry entry;
                if(cache.TryGetValue(key,out entry))entry.checking=false;
                running.Remove(key);
            }
        }
    }
    static void CheckOne(string key,FlowithModelInfo model,int count,string account){
        bool eligible=false;
        try{FlowithCowork.VerifyIndependentUnlimited(model.id,count,account);eligible=true;}catch{}
        lock(gate){
            Entry entry;
            if(!cache.TryGetValue(key,out entry)||!entry.checking)return;
            if(eligible){
                if(entry.refreshModels!=null)entry.refreshModels.Add(model.id);
                // Publish confirmed models immediately. An ineligible model is
                // removed as soon as its own probe finishes, while unrelated
                // old badges remain stable until their probes are resolved.
                entry.models.Add(model.id);
            } else entry.models.Remove(model.id);
        }
    }
}
}
