using System;
using System.Collections.Generic;
using PSAICanvas;

class DesignFlowProcessReplyTests {
    static int passed,failed;
    static void Check(bool value,string label){if(!value)throw new Exception(label);}
    static void Test(string label,Action action){try{action();passed++;Console.WriteLine("PASS "+label);}catch(Exception ex){failed++;Console.WriteLine("FAIL "+label+": "+ex.Message);}}
    static Dictionary<string,object> Run(string mode,string path){return DesignFlow.Run(new[]{mode},path);}
    static Exception Error(string mode,string path){try{Run(mode,path);}catch(Exception ex){return ex;}throw new Exception("A failed process was accepted");}
    static int Main(string[] args){
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        string path=args[0];
        Test("stdout success retains official data",()=>Check(Json.Str(Run("success",path),"value")=="expected","data changed"));
        Test("stderr official error keeps actionable code and message",()=>{
            var ex=Error("stderr-error",path) as DesignFlowException;
            Check(ex!=null,"structured official stderr error was lost");
            Check(Json.Str(DesignFlow.Object(ex.Response,"error"),"code")=="DESKTOP_OFFLINE","error code changed");
            Check(ex.Message.Contains("桌面端未运行")&&!ex.Message.Contains("契约不兼容"),"wrong error message");
        });
        Test("nonzero stdout success is rejected",()=>Error("failed-success",path));
        Test("stderr success cannot authorize a failed command",()=>Error("stderr-success",path));
        Test("valid stdout stays authoritative over stderr",()=>{
            var ex=Error("both-errors",path) as DesignFlowException;
            Check(ex!=null&&Json.Str(DesignFlow.Object(ex.Response,"error"),"code")=="PRIMARY","stderr replaced stdout");
        });
        Test("ordinary stderr is not exposed",()=>Check(!Error("malformed",path).ToString().Contains("PRIVATE_DIAGNOSTIC"),"raw stderr leaked"));
        Test("wrong stderr contract is rejected",()=>Check(!(Error("wrong-version",path) is DesignFlowException),"unsupported contract trusted"));
        Test("successful exit does not promote stderr error",()=>Check(!(Error("stderr-zero",path) is DesignFlowException),"zero-exit stderr was promoted"));
        Test("diagnostic stderr does not break stdout success",()=>Check(Json.Str(Run("success-noise",path),"value")=="expected","stderr noise broke success"));
        Test("empty successful output is rejected",()=>Error("empty",path));
        if(args.Length>1)Test("current official CLI read-only reply remains actionable",()=>{
            try{DesignFlow.Run(new[]{"canvas","current"},args[1]);}
            catch(DesignFlowException ex){Check(Json.Str(DesignFlow.Object(ex.Response,"error"),"code").Length>0,"official code lost");Console.WriteLine("LIVE official-error="+Json.Str(DesignFlow.Object(ex.Response,"error"),"code"));}
        });
        Console.WriteLine("PASSED "+passed+" FAILED "+failed);return failed==0?0:1;
    }
}
