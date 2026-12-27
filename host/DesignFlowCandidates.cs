using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
public sealed partial class FillBar {
    async Task DeliverDesignFlowCandidates(DesignFlowJobs store,DesignFlowJob task,string[] images,CancellationToken token){
        while(true){
            await DeliverAvailableCandidates(store,task,images,token);
            if(task.state!="running" || task.jobIds==null || task.jobIds.Length==0)return;
            token.ThrowIfCancellationRequested();
            images=await Task.Run(()=>store.RecoverMore(task,token),token);
        }
    }
    async Task DeliverAvailableCandidates(DesignFlowJobs store,DesignFlowJob task,string[] images,CancellationToken token){
        var candidates=DesignFlowJobs.Candidates(task,images);
        int total=Convert.ToInt32(candidates[0].delivery["count"]);
        batchTotal=total;generationProgress.IncludeCandidates(total);
        string batch=Json.Str(candidates[0].delivery,"batchId");
        var existing=results.Where(r=>Json.Str(r.Meta,"batchId")==batch).ToArray();
        foreach(var prior in existing){
            prior.Meta["variantCount"]=total;
            // A previously delivered one-image task used a standalone smart
            // object. Reuse its layer for the recovered fixed-group alternatives.
            if(total>1 && Json.Str(prior.Meta,"creationId").Length==0 && !BatchLayer.Shared(prior.Meta)){
                prior.Meta["candidateLegacyFile"]=LayerProperties.FileReference(prior);
                BatchLayer.SetCanvas(prior.Meta,ResultPath(prior));
            }
        }
        if(existing.Length>0)SaveResults();
        foreach(var candidate in candidates){
            token.ThrowIfCancellationRequested();
            var prior=existing.FirstOrDefault(r=>VariantGallery.Number(r)==candidate.index);
            if(prior==null || !ResultAvailable(prior))await DeliverGenerated(candidate.index,new[]{candidate.image},token,candidate.delivery);
            else{
                foreach(string step in new[]{"response","compose","save"})generationProgress.Complete(step,candidate.index);
                if(PendingPlacement.Selectable(prior))generationProgress.Complete("load",candidate.index);
            }
            // A journal flag alone cannot hide an absent result after a crash.
            // Result identity is batch + stable candidate number; no resubmission.
            if(!(task.candidateDelivered??new int[0]).Contains(candidate.slot))store.MarkCandidateDelivered(task,candidate.slot);
        }
    }
}
}
