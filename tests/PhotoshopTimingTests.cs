using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PSAICanvas;

// Isolated log contract only. Does not attach to PS, create windows or use COM.
class PhotoshopTimingTests {
    static int passed;
    static void Check(bool valid,string name){if(!valid)throw new Exception(name);Console.WriteLine("PASS: "+name);passed++;}
    static void Main(string[] args){
        string previous=Environment.GetEnvironmentVariable("PSAICANVAS_DATA_DIR");
        try{
            string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
            Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",folder);
            string path=Path.Combine(folder,"photoshop-operations.log");
            var timing=new PhotoshopDiagnostics(PhotoshopDiagnosticOperation.Placement);
            timing.Stage(PhotoshopDiagnosticStage.PreparationBegin);
            timing.Stage(PhotoshopDiagnosticStage.PreparationComplete);
            timing.Stage(PhotoshopDiagnosticStage.GuardReady);
            timing.Stage(PhotoshopDiagnosticStage.PlacementBegin);
            timing.Stage(PhotoshopDiagnosticStage.PlacementComplete);
            timing.Stage(PhotoshopDiagnosticStage.GuardLeaseReleased);
            Check(!File.Exists(path),"Stage measurements do not flush inside a PS transaction");
            bool invalid=false;try{timing.Stage((PhotoshopDiagnosticStage)999);}catch(ArgumentOutOfRangeException){invalid=true;}
            Check(invalid,"Only fixed diagnostic stage labels accepted");
            timing.Complete();timing.Dispose();
            string[] lines=File.ReadAllLines(path);
            Check(lines.Length==1 && lines[0].Contains("Placement") && lines[0].Contains(" complete "),"One correlated final record has actual complete state");
            Check(lines[0].IndexOf("PreparationComplete")<lines[0].IndexOf("GuardReady") && lines[0].IndexOf("PlacementComplete")<lines[0].IndexOf("GuardLeaseReleased"),"Preparation, guard lease and PS write phases remain distinguishable");
            var samples=Regex.Matches(lines[0],@"stageMs=(\d+) elapsedMs=(\d+)").Cast<Match>().ToArray();
            long previousMs=0;bool monotonic=samples.Length==6;
            foreach(var sample in samples){long delta=long.Parse(sample.Groups[1].Value),now=long.Parse(sample.Groups[2].Value);monotonic &= now>=previousMs && delta==now-previousMs;previousMs=now;}
            Check(monotonic,"Stage deltas and elapsed durations are internally consistent");
            timing.Dispose();Check(File.ReadAllLines(path).Length==1,"Repeated disposal does not duplicate an operation");
            using(var failed=new PhotoshopDiagnostics()){failed.Stage(PhotoshopDiagnosticStage.ScriptBegin);failed.Failed();}
            Check(File.ReadAllLines(path).Last().Contains(" failed "),"Failure persists without logging exception contents");
            using(var deferred=new PhotoshopDiagnostics(PhotoshopDiagnosticOperation.Placement)){deferred.Deferred();}
            Check(File.ReadAllLines(path).Last().Contains(" deferred "),"Busy or waiting placement is not reported complete");
            string all=File.ReadAllText(path);
            Check(!all.Contains(folder) && !all.Contains("data:image") && !all.Contains("DoJavaScript"),"Log contains no profile path, pixels or script body");
            string blocked=Path.Combine(folder,"not-a-folder");File.WriteAllText(blocked,"fixture");
            Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",blocked);
            using(var unavailable=new PhotoshopDiagnostics()){unavailable.Stage(PhotoshopDiagnosticStage.Connected);unavailable.Complete();}
            Check(true,"Unavailable diagnostics destination does not fail the operation");
            Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");
        }catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
        finally{Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",previous);}
    }
}
