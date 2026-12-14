using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using PSAICanvas;
class BatchCommitTests {
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void Commit(string temporary,string container){try{typeof(BatchLayer).GetMethod("CommitSharedFile",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{temporary,container});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    [STAThread]static void Main(string[] args){try{
        string folder=Path.Combine(Path.GetFullPath(args[0]),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string original=Path.Combine(folder,"variants.psd"),pending=Path.Combine(folder,"pending.psd");File.WriteAllText(original,"old");File.WriteAllText(pending,"new");
        using(var opened=new ManualResetEvent(false)){
            var release=new Thread(delegate(){using(var file=new FileStream(original,FileMode.Open,FileAccess.Read,FileShare.Read)){opened.Set();Thread.Sleep(180);}});release.Start();opened.WaitOne();Commit(pending,original);release.Join();
        }
        Check(File.ReadAllText(original)=="new" && !File.Exists(pending),"a short Photoshop PSD handle-release delay completes the same atomic commit without replaying a script");
        File.WriteAllText(pending,"second");bool rejected=false;var timer=Stopwatch.StartNew();using(var locked=new FileStream(original,FileMode.Open,FileAccess.Read,FileShare.Read)){try{Commit(pending,original);}catch(IOException){rejected=true;}}
        Check(rejected && timer.ElapsedMilliseconds<2000 && File.ReadAllText(original)=="new" && File.ReadAllText(pending)=="second","a persistent lock stops within a bounded interval and preserves both the previous PSD and incoming result");
        rejected=false;timer.Restart();try{Commit(Path.Combine(folder,"missing.psd"),original);}catch(FileNotFoundException){rejected=true;}
        Check(rejected && timer.ElapsedMilliseconds<400,"non-sharing failures are reported immediately without blanket retries");
    }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
}
