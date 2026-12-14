using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
class ParallelApiTests {
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static void Main(string[] args){try{Run(args).GetAwaiter().GetResult();}catch(Exception ex){Console.WriteLine("FAIL: "+ex.Message);Environment.ExitCode=1;}}
    static async Task Run(string[] args){
        string png=System.IO.File.ReadAllText(args[1]);
        using(var client=new ApiClient())foreach(string model in new[]{"seedream-5-pro","gemini-nano-banana-2.1","image-test"}){
            var settings=new Dictionary<string,object>{{"baseUrl",args[0]},{"imageModel",model},{"imageProtocol",model.StartsWith("gemini")?"gemini":"openai"},{"extra","{}"}};
            var order=new List<int>();int active=0,maxActive=0;var clock=Stopwatch.StartNew();
            await GenerationBatch.Run<string[]>(4,(index,token)=>Task.Run(()=>client.Generate(settings,"local-test-only","parallel-"+index,new[]{png},"2K",token,png),token),async(index,images,token)=>{
                active++;maxActive=Math.Max(maxActive,active);Check(images.Length==1 && images[0].StartsWith("data:image/png;base64,"),model+" image "+index+" arrives while other requests are running");
                order.Add(index);await Task.Delay(150,token);active--;
            },CancellationToken.None);
            Check(order.SequenceEqual(new[]{2,4,1,3}),model+" consumes actual HTTP responses in completion order with stable variant numbers");
            Check(maxActive==1,model+" has one serialized Photoshop consumer across four network requests");
            Check(clock.Elapsed.TotalSeconds<5,model+" passes the four-request server barrier without queuing behind another generated image");
        }
    }
}
