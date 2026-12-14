// Explicit, interactive isolated-document regression. Never called by the default test suite.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
class CropModalIntegrationTests {
    static object Run(string script){try{return typeof(Photoshop).GetMethod("Run",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{script});}catch(TargetInvocationException ex){throw ex.InnerException ?? ex;}}
    static void Main(string[] args){Test(args).GetAwaiter().GetResult();}
    static async Task Test(string[] args){
        string sessionFile=Path.GetFullPath(args[1]);
        if(args[0]=="prepare") {
            var info=Run("var previous=app.documents.length?app.activeDocument.id:0,tool=app.currentTool;var d=app.documents.add(UnitValue(640,'px'),UnitValue(480,'px'),72,'AI Fill crop modal regression',NewDocumentMode.RGB,DocumentFill.WHITE);d.backgroundLayer.isBackgroundLayer=false;return {original:previous,test:d.id,tool:tool};");
            File.WriteAllText(sessionFile,Json.Encode(info));Console.WriteLine("Created isolated crop fixture.");return;
        }
        var session=Json.Object(File.ReadAllText(sessionFile));
        if(args[0]=="commit") {
            var crop=typeof(Photoshop).Assembly.GetType("PSAICanvas.CropCommit");
            var method=crop.GetMethod("TryCommit",BindingFlags.NonPublic|BindingFlags.Static);
            var windowType=typeof(Photoshop).Assembly.GetType("PSAICanvas.PhotoshopWindow");
            var window=(IntPtr)windowType.GetMethod("Find",BindingFlags.NonPublic|BindingFlags.Static,null,Type.EmptyTypes,null).Invoke(null,null);
            bool committed=false;
            using(var token=new CancellationTokenSource(TimeSpan.FromSeconds(15))) {
                var doc=await CaptureWaiter.Capture(()=>FillCapture.ActiveDocumentInfo(),()=>CaptureAccess.Ready,Console.WriteLine,token.Token,300,()=>{
                    committed=(bool)method.Invoke(null,new object[]{window,"AI Fill crop modal regression",new Func<bool>(()=>true)});return committed;
                });
                if(!committed || Convert.ToInt32(doc["docId"])!=Convert.ToInt32(session["test"]) || Convert.ToInt32(doc["docWidth"])<=640)throw new Exception("Expected automatic commit in the original expanded crop fixture.");
                Console.WriteLine("PASS: pending crop committed automatically; original document, expanded dimensions; no manual Enter or API calls.");
            }
            return;
        }
        if(args[0]=="cleanup") {
            Run("var s="+Json.Encode(session)+",current=app.documents.length?app.activeDocument.id:0,tool=app.currentTool;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.test){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}var restore=current===s.test?s.original:current;for(var j=0;j<app.documents.length;j++)if(app.documents[j].id===restore){app.activeDocument=app.documents[j];break;}app.currentTool=current===s.test?s.tool:tool;return true;");
            Console.WriteLine("Restored original document and tool.");return;
        }
        if(args[0]=="probe") {
            try{var d=FillCapture.ActiveDocumentInfo();Console.WriteLine("PS ready; isolated fixture active: "+(Convert.ToInt32(d["docId"])==Convert.ToInt32(session["test"])));}
            catch(PhotoshopBusyException ex){Console.WriteLine("PS crop preview classified as busy; native HRESULT: "+unchecked((uint)ex.InnerException.HResult).ToString("X8"));}
            return;
        }
        int waits=0;
        using(var token=new CancellationTokenSource(TimeSpan.FromMinutes(2))) {
            var doc=await CaptureWaiter.Capture(()=>FillCapture.ActiveDocumentInfo(),()=>CaptureAccess.Ready,text=>{if(++waits==1)Console.WriteLine("WAITING: Photoshop crop preview; no API request submitted.");},token.Token);
            if(waits==0 || Convert.ToInt32(doc["docId"])!=Convert.ToInt32(session["test"]))throw new Exception("Expected to wait and resume in the isolated fixture.");
            Console.WriteLine("PASS: real pending Photoshop crop resumed automatically after confirmation; same document; no API calls.");
        }
    }
}
