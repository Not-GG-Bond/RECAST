using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using PSAICanvas;

// Isolate only the PS boundary. Compile the actual Capture source, export the
// script emitted by the public method, then execute it against the AM fixture.
namespace PSAICanvas {
public sealed class MoveRepairFrame { public int documentId,layerId,width,height;public string historyId,photoshopSession;public Dictionary<string,object> target;public byte[] png,layerPng; }
public static class Json {
    public static string Encode(object v){return new JavaScriptSerializer().Serialize(v);}
    public static string Str(IDictionary<string,object> d,string k){return d!=null&&d.ContainsKey(k)?Convert.ToString(d[k]):"";}
}
public static partial class FillCapture {
    public static string Script;public static int Calls;
    static object Run(string s){Calls++;Script=s;return true;}
    static object RunSnapshot(string s){throw new Exception("Capture must not execute in this fixture");}
}
}
class MoveRepairTargetScriptTests {
    static void Check(bool b,string s){if(!b)throw new Exception(s);Console.WriteLine("PASS: "+s);}
    static void Main(string[] args){
        var f=new MoveRepairFrame{documentId=80,layerId=4,width=256,height=256,historyId="105",target=new Dictionary<string,object>{{"docName","AI Fill boundary TEST A"}}};
        Check(FillCapture.MoveRepairStillCurrent(f,"90"),"public validator builds frozen target read");
        File.WriteAllText(args[0],FillCapture.Script);int n=FillCapture.Calls;
        Check(!FillCapture.MoveRepairStillCurrent(null,"90"),"missing frame rejected before PS");
        Check(!FillCapture.MoveRepairStillCurrent(f,"bad"),"invalid before history rejected before PS");
        Check(!FillCapture.MoveRepairStillCurrent(f,"105"),"unchanged before/after rejected before PS");
        Check(!FillCapture.MoveRepairStillCurrent(f,"0"),"invalid zero history rejected before PS");
        f.layerId=0;Check(!FillCapture.MoveRepairStillCurrent(f,"90"),"invalid layer identity rejected before PS");
        Check(n==FillCapture.Calls,"invalid inputs never call PS boundary");
    }
}
