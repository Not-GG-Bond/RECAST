using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class ProductWorkflowTests {
    static int checks;
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);checks++;}
    static void Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("Checks: "+checks+"; no Photoshop, image generation, model request or window.");}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
    static async Task Run(){
        foreach(string id in new[]{ProductWorkflow.Remove,ProductWorkflow.Lighting}){
            var skill=new ProductWorkflow(id,"保留手中的番茄，参考 @参考图3");
            Check(skill.Count("4",false)==2,id+" defaults to two independent outputs, ignoring unrelated ordinary count");
            foreach(int count in new[]{1,2,3,4})Check(skill.Count(count.ToString(),true)==count,id+" honors explicitly chosen skill count "+count);
            bool invalid=false;try{skill.Count("0",false);}catch{invalid=true;}Check(invalid,id+" rejects invalid count before defaulting");
            int refine=0;
            var references=new[]{new ReferenceInput{Name="product",DataUrl="unused-no-image-decode",MentionId=3,Role="identity",Note="",Source="upload"}};
            var batch=await GenerationPromptBatch.Prepare(null,null,"codex","", "unused",references,false,false,2,null,
                text=>{refine++;throw new Exception("must not call planning");},CancellationToken.None,true,true,null,null,skill);
            Check(batch.Prompts.Length==2 && batch.Understanding==null && refine==0,id+" direct skill has no hidden language/visual call");
            Check(batch.Prompts.All(p=>p.Contains("@参考图3") && p.Contains("参考图3")),id+" preserves reference identifiers");
            Check(batch.Prompts.All(p=>p.Contains("内部孔洞") && p.Contains("选区外")),id+" keeps exact selection/hole scope in instruction");
            Check(batch.Prompts.All(p=>p.Contains("场景定位") || p.Contains("场景")),id+" retains scene context");
            Check(!batch.Prompts.Any(p=>p.Contains("空提示词生成式填充")),id+" never uses empty generic fill instruction");
            Check(skill.Prompt(1,true).Contains("完整底图"),id+" supports global edit without a selection");
            Check(skill.Label(1)!=skill.Label(2),id+" output metadata labels are distinct");
            using(var stop=new CancellationTokenSource()){
                stop.Cancel();bool cancelled=false;try{await GenerationPromptBatch.Prepare(null,null,"direct","", "unused",references,false,false,2,null,null,stop.Token,false,false,null,null,skill);}catch(OperationCanceledException){cancelled=true;}
                Check(cancelled,id+" cancellation prevents prompt submission");
            }
        }
        var removal=new ProductWorkflow(ProductWorkflow.Remove,"").Prompt(1,true);
        Check(removal.Contains("手指") && removal.Contains("食物") && removal.Contains("位置、体积和外形"),"removal protects hands and food instead of deleting connected objects");
        var lighting=new ProductWorkflow(ProductWorkflow.Lighting,"").Prompt(1,true);
        Check(lighting.Contains("位置、比例、角度、结构") && lighting.Contains("不换材质"),"lighting retains geometry and product material");
        Check(!ProductWorkflow.Supports("move-repair"),"unproven automatic movement completion is not exposed as implemented");
        var gates=new[]{new TaskCompletionSource<string>(),new TaskCompletionSource<string>()};int started=0,delivered=0;
        var running=GenerationBatch.Run<string>(2,(index,token)=>{started++;return gates[index-1].Task;},(index,value,token)=>{delivered++;return Task.FromResult(true);},CancellationToken.None);
        Check(started==2 && delivered==0,"two-image skill uses independent one-image requests, including free channels without n=2");
        gates[1].SetResult("second");gates[0].SetResult("first");await running;
        Check(delivered==2,"both independent results reach the shared serialized delivery path");
    }
}
