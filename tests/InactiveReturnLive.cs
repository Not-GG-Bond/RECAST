using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using PSAICanvas;

// Called only with IDs/names created by the live MCP fixture. No Main/Form,
// provider, credentials or persistent result-store modifications.
class InactiveReturnLive {
    static Dictionary<string,object> report=new Dictionary<string,object>();
    static object Run(string code) {
        try{return typeof(Photoshop).GetMethod("Run",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{code});}
        catch(TargetInvocationException e){throw e.InnerException??e;}
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    static void Attempt(string name,Action work){try{work();report[name]=new{ok=true};}catch(Exception e){report[name]=new{ok=false,error=e.ToString()};Console.WriteLine("FAILED "+name+": "+e.Message);}}
    [STAThread]static void Main(string[] args){
        var input=Json.Object(File.ReadAllText(args[0]));
        var a=(Dictionary<string,object>)input["a"];var b=(Dictionary<string,object>)input["b"];
        string folder=Json.Str(input,"folder"),image=Path.Combine(folder,"patch.png");
        using(var bitmap=new Bitmap(32,24)){using(var g=Graphics.FromImage(bitmap))g.Clear(Color.FromArgb(255,230,40,70));bitmap.Save(image,ImageFormat.Png);}
        int aId=Convert.ToInt32(a["document_id"]),bId=Convert.ToInt32(b["document_id"]);
        string aName=Json.Str(a,"expected_name"),bName=Json.Str(b,"expected_name");
        Func<string> working=()=>Json.Encode(Run("if(app.activeDocument.id!=="+bId+" || app.activeDocument.name!=="+Json.Encode(bName)+")throw Error('Working fixture is not active');var d=app.activeDocument,r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));return {id:d.id,layer:d.activeLayer.id,history:executeActionGet(r).getInteger(stringIDToTypeID('ID')),layers:d.layers.length,channels:d.channels.length,saved:d.saved};"));
        try{
            Check(Convert.ToBoolean(Run("var a=null;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+aId+" && app.documents[i].name==="+Json.Encode(aName)+")a=app.documents[i];return a!==null && app.activeDocument.id==="+bId+";")),"Exact MCP fixtures exist and B is active");
            string before=working();int single=0,shared=0;
            var meta=new Dictionary<string,object>{{"docId",aId},{"docName",aName},{"docWidth",96},{"docHeight",64},{"bounds",new[]{16,12,48,36}},{"variant",1},{"variantCount",1},{"sourceLayerId",1}};
            Attempt("single",()=>{single=FillCapture.Place(image,meta,true);Check(single>0 && before==working(),"Production single placement in inactive A returns with B editing state intact");});
            var sharedMeta=new Dictionary<string,object>(meta);sharedMeta["batchId"]="mcp-return-"+Guid.NewGuid().ToString("N");sharedMeta["variantCount"]=2;BatchLayer.SetCanvas(sharedMeta,image);
            var allowed=new[]{Json.Str(sharedMeta,"containerFile")};
            Attempt("sharedFirst",()=>{shared=BatchLayer.Apply(image,sharedMeta,0,allowed,true);Check(shared>0 && before==working(),"Production first shared PSD comp loads in inactive A and preserves B");});
            if(shared>0)Attempt("sharedSecond",()=>{var next=new Dictionary<string,object>(sharedMeta);next["variant"]=2;BatchLayer.SetCanvas(next,image,sharedMeta);Check(BatchLayer.Apply(image,next,shared,allowed,true)==shared && before==working(),"Production second comp reuses same A layer and preserves B");});
            if(single>0)Attempt("presentCreation",()=>{FillCapture.PresentCreationVersion(meta,single,new[]{single,shared});Check(before==working(),"Production creation presentation works in inactive A and preserves B");});
            report["workingBefore"]=before;report["workingAfter"]=working();report["singleLayerId"]=single;report["sharedLayerId"]=shared;
        }catch(Exception e){report["error"]=e.ToString();Environment.ExitCode=1;}
        finally{File.WriteAllText(Path.Combine(folder,"production-report.json"),Json.Encode(report));}
    }
}
