"""One-time source refactor for the Flowith delivery integration."""
from pathlib import Path
root=Path(__file__).resolve().parents[1]
p=root/'host/Program.cs'
s=p.read_text('utf-8-sig')
start=s.index('                        string currentPrompt=batchPrompts[index-1];batchCurrent=batchSaved+1;')
end=s.index('                    },job.Token);',start)
body=s[start:end]
body=body.replace('string currentPrompt=batchPrompts[index-1];','string currentPrompt=Json.Str(delivery,"prompt");')
body=body.replace('if(understanding!=null){resultMeta["understandingModel"]=understanding.Model;resultMeta["understandingEffort"]=understanding.Effort;}','if(Json.Str(delivery,"understandingModel").Length>0){resultMeta["understandingModel"]=delivery["understandingModel"];resultMeta["understandingEffort"]=delivery["understandingEffort"];}')
body=body.replace('Json.Str(data,"prompt")','Json.Str(delivery,"userPrompt")')
method='''    async Task DeliverGenerated(int index,string[] images,CancellationToken token,Dictionary<string,object> delivery){
        var plan=Json.Serializer().Deserialize<GenerationPlan>(Json.Str(delivery,"plan"));
        var meta=(Dictionary<string,object>)delivery["meta"];var snapshot=(Dictionary<string,object>)delivery["settings"];
        string reference=Json.Str(delivery,"reference"),mask=Json.Str(delivery,"mask"),batchId=Json.Str(delivery,"batchId"),batchOutputDirectory=Json.Str(delivery,"output");
        string instruction=Json.Str(delivery,"instruction"),promptMode=Json.Str(delivery,"promptMode");
        bool expanding=Json.Bool(delivery,"expanding"),fullImage=Json.Bool(delivery,"fullImage");int count=Convert.ToInt32(delivery["count"]);
        var workflow=Json.Bool(delivery,"workflow")?new StainlessWorkflow(Json.Str(delivery,"userPrompt")):null;
        if(results.Any(r=>Json.Str(r.Meta,"batchId")==batchId && Json.Str(r.Meta,"variant")==index.ToString()))return;
'''+body+'''    }
'''
s=s[:start]+'''                        await DeliverGenerated(index,images,token,deliveries[index-1]);
                        if(flowithRequests[index-1]!=null)flowithJobs.MarkDelivered(flowithRequests[index-1].requestId);
'''+s[end:]
s=s.replace('    async void OnMessage(',method+'    async void OnMessage(')
s=s.replace('var snapshot=new Dictionary<string,object>(settings);if(workflow!=null)workflow.Configure(snapshot);','var snapshot=FlowithJobs.Snapshot(settings);if(workflow!=null){if(Json.Str(snapshot,"generationChannel")=="flowith")throw new Exception("不锈钢技能使用原 API 渠道，请先切换渠道。");workflow.Configure(snapshot);}')
s=s.replace('plan.sourceSize=workflow!=null', 'plan.smartOutpaint=Json.Bool(data,"smartOutpaint");\n                    plan.sourceSize=workflow!=null')
s=s.replace('                    Func<string,Task<string>> legacyRefine=null;', '''                    bool flowithChannel=Json.Str(snapshot,"generationChannel","api")=="flowith";
                    if(flowithChannel){
                        var state=await Task.Run(()=>FlowithCowork.ReadState());
                        if(!state.loggedIn)throw new Exception("请先在设置中连接 Flowith。");
                        FlowithJobs.ValidateInputs((state.models??new FlowithModelInfo[0]).FirstOrDefault(m=>m.id==Json.Str(snapshot,"imageModel")),inputImages.Length);
                    }
                    Func<string,Task<string>> legacyRefine=null;''')
needle='''                    Status("后台"+(count>1?"并行生成 ":"生成 ")+count+" 张 · 完成一张就载入一张 · 你可以继续编辑","generate");'''
replacement='''                    var deliveries=Enumerable.Range(1,count).Select(i=>new Dictionary<string,object>{
                        {"plan",Json.Encode(plan)},{"meta",new Dictionary<string,object>(meta)},{"settings",new Dictionary<string,object>(snapshot)},
                        {"reference",reference},{"mask",mask},{"batchId",batchId},{"output",batchOutputDirectory},{"instruction",instruction},
                        {"promptMode",promptMode},{"expanding",expanding},{"fullImage",fullImage},{"count",count},{"index",i},
                        {"prompt",batchPrompts[i-1]},{"workflow",workflow!=null},{"userPrompt",Json.Str(data,"prompt")},
                        {"understandingModel",understanding==null?"":understanding.Model},{"understandingEffort",understanding==null?"":understanding.Effort}
                    }).ToArray();
                    var flowithRequests=new FlowithJob[count];var flowithJobs=new FlowithJobs(folder);
                    if(flowithChannel){
                        // Local reference files for dry-run; official --dry-run cannot upload.
                        string checkDir=Path.Combine(folder,"temp","flowith-preflight-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(checkDir);
                        try{
                            var checkRefs=inputImages.Select((image,i)=>{string f=Path.Combine(checkDir,i+".png");File.WriteAllBytes(f,Convert.FromBase64String(image.Substring(image.IndexOf(',')+1)));return f;}).ToArray();
                            foreach(string text in batchPrompts.Distinct()){
                                var preview=await Task.Run(()=>FlowithCowork.Preflight(text,Json.Str(snapshot,"imageModel"),plan.aspect,plan.size,count,checkRefs,Json.Str(snapshot,"flowithCanvas")));
                                FlowithCowork.EnforceCostProtection(preview,Json.Bool(snapshot,"flowithAllowCredits"));
                            }
                        }finally{foreach(string f in Directory.GetFiles(checkDir))File.Delete(f);Directory.Delete(checkDir);}
                        job.Token.ThrowIfCancellationRequested();
                        for(int i=0;i<count;i++)flowithRequests[i]=flowithJobs.Create(Json.Str(snapshot,"flowithCanvas"),1,deliveries[i]);
                    }
'''+needle
assert needle in s;s=s.replace(needle,replacement)
old='''Task.Run(()=>api.Generate(snapshot,key,batchPrompts[index-1],inputImages,plan.size,token,expanding || Json.Bool(snapshot,"sendMask",true)?prepared.Images[1]:null,prepared.Context==null?null:Json.Str(prepared.Context,"rectangleGuide")),token),'''
new='''flowithChannel?Task.Run(()=>flowithJobs.Submit(flowithRequests[index-1],batchPrompts[index-1]+(fullImage?"":"\\n图片1为主图；按提示范围编辑，区域保护由插件完成。"),Json.Str(snapshot,"imageModel"),plan.aspect,plan.size,inputImages,token),token):
                        Task.Run(()=>api.Generate(snapshot,key,batchPrompts[index-1],inputImages,plan.size,token,expanding || Json.Bool(snapshot,"sendMask",true)?prepared.Images[1]:null,prepared.Context==null?null:Json.Str(prepared.Context,"rectangleGuide")),token),'''
assert old in s;s=s.replace(old,new)
needle='''            case "startup-setting":'''
new='''            case "flowith-state":value=await Task.Run(()=>FlowithCowork.ReadState());break;
            case "flowith-login":if(job!=null)throw new Exception("请先等待当前任务结束。");value=await Task.Run(()=>FlowithCowork.Login());break;
            case "flowith-jobs":value=new FlowithJobs(folder).List();break;
            case "flowith-recover":
                if(job!=null || capturingReference || placing)throw new Exception("请先等待当前任务结束。");
                var recoverStore=new FlowithJobs(folder);var recoverJob=recoverStore.Load(Json.Str(data,"requestId"));
                if(recoverJob.state=="delivered"){value=true;break;}
                job=new CancellationTokenSource(TimeSpan.FromMinutes(10));
                try{
                    var delivery=recoverJob.delivery;if(delivery==null)throw new Exception("原任务缺少回填上下文，未重新提交。");
                    currentBatchId=Json.Str(delivery,"batchId");batchTotal=Convert.ToInt32(delivery["count"]);batchSaved=results.Count(r=>Json.Str(r.Meta,"batchId")==currentBatchId);generationProgress.Start(batchTotal);Status("只查询 Flowith 原任务，不重复提交…","generate");
                    var recovered=await Task.Run(()=>recoverStore.Recover(recoverJob.requestId,job.Token));
                    await DeliverGenerated(Convert.ToInt32(delivery["index"]),recovered,job.Token,delivery);recoverStore.MarkDelivered(recoverJob.requestId);value=true;
                }finally{job.Dispose();job=null;Status();}break;
'''+needle
assert needle in s;s=s.replace(needle,new)
p.write_text(s,'utf-8-sig')
