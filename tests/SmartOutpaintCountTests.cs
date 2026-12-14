using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class SmartOutpaintCountTests {
    static int checks;
    static void Check(bool condition,string label){if(!condition)throw new Exception(label);checks++;Console.WriteLine("PASS: "+label);}
    static void Main(string[] args){try{Run(args[0]).GetAwaiter().GetResult();Console.WriteLine(checks+" PASS; no Photoshop, image request, network or window.");}catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
    static async Task Run(string packetFile){
        var packets=Json.Serializer().Deserialize<object[]>(File.ReadAllText(packetFile));
        Check(packets.Length==24,"bridge packets cover three channels and every ordinary count/explicit state");
        foreach(var value in packets){
            var packet=(Dictionary<string,object>)value;var data=(Dictionary<string,object>)packet["data"];
            string label=Json.Str(packet,"caseName"),requested=Json.Str(data,"count","1");
            bool explicitCount=GenerationBatch.IsCountExplicit(requested,data.ContainsKey("countExplicit")&&data["countExplicit"] is bool?(bool?)data["countExplicit"]:null);
            int initial=GenerationBatch.ResolveCount(requested,explicitCount,false,false);
            int maximum=explicitCount?initial:4;
            Check(initial==2&&maximum==2,label+": host initial count/progress reservation are two");
            foreach(bool expanding in new[]{false,true}){
                int count=GenerationBatch.ResolveCount(requested,explicitCount,expanding,false);
                Check(count==2,label+": final count remains two, expanding="+expanding);
            }
            var prompts=await GenerationPromptBatch.Prepare(null,null,"direct",Json.Str(data,"prompt"),"unused",new ReferenceInput[0],false,true,initial,null,null,CancellationToken.None);
            Check(prompts.Prompts.Length==2,label+": real prompt preparation produces exactly two instructions");
            int generated=0,consumed=0;
            await GenerationBatch.Run<int>(initial,(index,token)=>{generated++;return Task.FromResult(index);},(index,result,token)=>{consumed++;return Task.FromResult(true);},CancellationToken.None);
            Check(generated==2&&consumed==2,label+": real shared scheduler requests/consumes exactly two outputs");
        }
        Check(GenerationBatch.ResolveCount("1",false,true,false)==4,"ordinary implicit expansion retains the existing four-image rule");
        foreach(string count in new[]{"1","2","3","4"}){
            Check(GenerationBatch.ResolveCount(count,true,true,false)==int.Parse(count),"ordinary explicit expansion count remains "+count);
            Check(GenerationBatch.ResolveCount(count,true,false,false)==int.Parse(count),"ordinary explicit fill count remains "+count);
        }
        Check(GenerationBatch.ResolveCount("1",false,false,true)==4,"stainless workflow retains four variants");
        foreach(string skill in new[]{ProductWorkflow.Remove,ProductWorkflow.Lighting})
            Check(new ProductWorkflow(skill,"").Count("4",false)==2,skill+": product default remains two");
    }
}
