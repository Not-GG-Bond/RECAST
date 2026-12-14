using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using PSAICanvas;

// Protocol-only fixture. Never installs files, starts the plugin or queries PS.
public static class UpdateHandshakeFixture
{
    public static int Main(string[] args)
    {
        if(args.Length!=2 || args[0]!="--plan")return 4;
        var plan=UpdateJson.Object(File.ReadAllText(args[1],Encoding.UTF8));
        string target=UpdateJson.String(plan,"target",""),profile=UpdateJson.String(plan,"profile","");
        string mode=File.ReadAllText(Path.Combine(target,"fake-helper-mode.txt")).Trim();
        File.WriteAllText(Path.Combine(profile,"mock-plan.json"),UpdateJson.Serialize(plan),new UTF8Encoding(false));
        if(mode=="exit")return 5;
        if(mode=="late")Thread.Sleep(650);
        string ready=UpdateJson.String(plan,"readyFile",""),operation=UpdateJson.String(plan,"operationId","");
        if(mode=="mismatch")operation=Guid.NewGuid().ToString("N");
        string temporary=ready+".tmp";
        File.WriteAllText(temporary,UpdateJson.Serialize(new{ok=mode!="fail",operationId=operation,error=mode=="fail"?"fixture package rejected":null,waitingPhotoshop=false}),new UTF8Encoding(false));
        File.Move(temporary,ready);
        if(mode=="ready" || mode=="late"){
            string accepted=UpdateJson.String(plan,"acceptanceFile","");var clock=Stopwatch.StartNew();
            while(!File.Exists(accepted) && clock.ElapsedMilliseconds<3500)Thread.Sleep(25);
            File.WriteAllText(Path.Combine(profile,"mock-accepted.txt"),File.Exists(accepted)?"accepted":"not-accepted");
        }
        return 0;
    }
}
