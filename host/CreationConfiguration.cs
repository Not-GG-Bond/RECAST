using System;
using System.Collections.Generic;
using System.Linq;

namespace PSAICanvas {
// Display-only: reuse an already authenticated catalogue; never start network
// requests, infer free entitlement or authorize credits while opening creation.
internal static class CreationConfiguration {
    internal static object Read(IDictionary<string,object> settings,FlowithState catalog,DateTime readAt,DateTime now){
        string channel=Json.Str(settings,"generationChannel","api"),prefix=channel=="flowith"?"flowith":channel=="designflow"?"designflow":"api";
        string model=Json.Str(settings,channel=="api"?"imageModel":prefix+"Model"),count=Json.Str(settings,prefix+"Count","1");
        string price=channel=="api"?"价格未知（云端按接口实际计费）":"价格未知（本次提交前预检）";
        if(channel=="flowith" && catalog!=null && catalog.loggedIn && now>=readAt && now-readAt<=TimeSpan.FromMinutes(5)
            && !string.IsNullOrEmpty(catalog.userId) && catalog.userId==Json.Str(settings,"flowithAccountId")){
            var selected=(catalog.models??new FlowithModelInfo[0]).FirstOrDefault(m=>m.id==model);
            if(selected!=null && selected.estimatedCredits.HasValue){
                int jobs;if(!int.TryParse(count,out jobs) || jobs<1)jobs=1;
                price=ModelPriceInfo.FromFlowithCatalog(new Dictionary<string,object>{{"estimatedCredits",selected.estimatedCredits.Value},{"generationBatchSize",selected.generationBatchSize}}).Display(jobs);
            }
        }
        return new{channel=channel,model=model,count=count,size=Json.Str(settings,channel=="api"?"resolution":prefix+"Size","auto"),aspect=Json.Str(settings,prefix+"Aspect","auto"),price=price};
    }
}
}
