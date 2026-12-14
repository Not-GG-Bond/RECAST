// Offline boundary test: compile production FillCapture/SelectionRelease with
// fake Photoshop exports. No COM, windows, user input or network is used.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using PSAICanvas;

class CaptureShieldBoundaryTests {
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static void Main(string[] args){
        string folder=args[0];Directory.CreateDirectory(folder);
        try{
            Photoshop.Reset();
            var result=FillCapture.Capture(folder);
            Check(Photoshop.Snapshots==1 && PhotoshopRedrawScope.Begins==1,"one protected Photoshop export transaction, without an outer capture lease");
            Check(PsdSelectionMask.Reads==1 && ApiClient.Encodes==3,"mask, edit pixels and preview encoded outside the capture shield lease");
            Check(Convert.ToString(result["mask"])=="exact irregular mask with hole" && Convert.ToString(result["image"])=="data:3","capture retains returned mask and pixels");
            Check(Directory.GetFiles(folder).Length==0 && PhotoshopRedrawScope.Leases==0,"successful capture cleans temporary PNG and PSD exports");

            Photoshop.Reset();PsdSelectionMask.Fail=true;bool failed=false;
            try{FillCapture.CaptureForGeneration(folder,"fill","");}catch(InvalidDataException){failed=true;}
            Check(failed && Photoshop.PlainCalls==0 && ApiClient.Encodes==0,"mask decoding failure does not deselect or encode an incomplete capture");
            Check(Directory.GetFiles(folder).Length==0 && PhotoshopRedrawScope.Leases==0,"mask failure releases capture lease and removes all exports");

            Photoshop.Reset();Photoshop.FailSnapshot=true;failed=false;
            try{FillCapture.Capture(folder);}catch(InvalidOperationException){failed=true;}
            Check(failed && PsdSelectionMask.Reads==0 && PhotoshopRedrawScope.Leases==0 && Directory.GetFiles(folder).Length==0,"Photoshop export error preserves exception and cleans exports/lease");

            Photoshop.Reset();Photoshop.Global=true;result=FillCapture.Capture(folder);
            Check(PsdSelectionMask.Reads==0 && Convert.ToString(result["mask"]).StartsWith("data:"),"full-canvas mask encoding remains outside protected export");

            Photoshop.Reset();FillCapture.ValidateCreationVersion(new Dictionary<string,object>{{"docId",17}},9,new[]{9,10});
            Check(Photoshop.PlainCalls==1 && Photoshop.Snapshots==0 && PhotoshopRedrawScope.Begins==0,"read-only version validation does not acquire a screenshot shield");
        }finally{foreach(string path in Directory.GetFiles(folder))File.Delete(path);}
    }
}

namespace PSAICanvas {
public sealed class PhotoshopBusyException:Exception{public PhotoshopBusyException(Exception inner):base("busy",inner){}}
public static class Json {
    static readonly JavaScriptSerializer Serializer=new JavaScriptSerializer();
    public static string Encode(object value){return Serializer.Serialize(value);}
    public static string Str(IDictionary<string,object> obj,string key){object value;return obj.TryGetValue(key,out value)?Convert.ToString(value):"";}
    public static bool Bool(IDictionary<string,object> obj,string key){object value;return obj.TryGetValue(key,out value) && value is bool && (bool)value;}
    public static object[] Array(IDictionary<string,object> obj,string key){return (object[])obj[key];}
}
public sealed class PhotoshopRedrawScope:IDisposable {
    public static int Leases,Begins;
    public static PhotoshopRedrawScope Begin(){Leases++;Begins++;return new PhotoshopRedrawScope();}
    public void Dispose(){Leases--;}
}
public static class ApiClient {
    public static int Encodes;
    public static string DataUrl(byte[] bytes){if(PhotoshopRedrawScope.Leases!=0)throw new Exception("encoding retains an outer shield lease");Encodes++;return "data:"+bytes.Length;}
}
public static class PsdSelectionMask {
    public static bool Fail;public static int Reads;
    public static string Read(string path,double overlap){
        if(PhotoshopRedrawScope.Leases!=0)throw new Exception("mask decoding retains an outer shield lease");
        if(!File.Exists(path))throw new Exception("missing exported mask");Reads++;
        if(Fail)throw new InvalidDataException("test corrupt mask");
        ApiClient.DataUrl(File.ReadAllBytes(path));return "exact irregular mask with hole";
    }
}
public static class Photoshop {
    public static int Snapshots,PlainCalls;public static bool FailSnapshot,Global;
    public static void Reset(){Snapshots=PlainCalls=0;FailSnapshot=Global=false;PhotoshopRedrawScope.Begins=0;ApiClient.Encodes=0;PsdSelectionMask.Reads=0;PsdSelectionMask.Fail=false;}
    static object Run(string body){PlainCalls++;return true;}
    static object RunWithoutRedraw(string body){
        Snapshots++;
        using(PhotoshopRedrawScope.Begin()){
            foreach(Match match in Regex.Matches(body,"new File\\((\"(?:\\\\.|[^\"\\\\])*\")")){
                string path=new JavaScriptSerializer().Deserialize<string>(match.Groups[1].Value);
                if(path.EndsWith("-selection"))path+=".psd";
                File.WriteAllBytes(path,new byte[]{1,2,3});
            }
            if(FailSnapshot)throw new InvalidOperationException("test export failure");
            // No history proof: success below must not invoke native input APIs.
            // The failure test reaches the real releaseSelection branch only
            // if production incorrectly ignores a failed mask read.
            return new Dictionary<string,object>{{"global",Global},{"pixelWidth",2},{"pixelHeight",2},{"selectionPsb",false},{"previewBounds",new[]{0,0,2,2}}};
        }
    }
}
}
