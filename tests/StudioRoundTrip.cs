using System;
using System.Drawing;
using System.IO;
using PSAICanvas;
using Map=System.Collections.Generic.Dictionary<string,object>;
class StudioRoundTrip {
    [STAThread] static void Main(string[] args){
        var snapshot=FillCapture.CaptureStudio(args[0]);
        var meta=(Map)snapshot["meta"];
        if(Json.Str(meta,"docName")!="RECAST-QA-231544" || Convert.ToInt32(meta["docId"])!=Convert.ToInt32(args[1]))throw new Exception("Test document mismatch");
        if(!meta.ContainsKey("captureHistoryId") || snapshot.ContainsKey("mask"))throw new Exception("Bad capture");
        Console.WriteLine("Captured history "+meta["captureHistoryId"]);
        FillCapture.VerifyStudioTarget(meta);
        var filename=Path.Combine(args[0],"02.png");
        using(var image=new Bitmap(640,480)){
            using(var g=Graphics.FromImage(image))g.FillRectangle(Brushes.Red,110,105,250,150);
            image.Save(filename,System.Drawing.Imaging.ImageFormat.Png);
        }
        FillCapture.ImportLayers(meta,new[]{filename});
        try{FillCapture.VerifyStudioTarget(meta);}catch(Exception ex){if(ex.Message.Contains("原画面已修改")){Console.WriteLine("PASS: selective import, changed history rejected");return;}throw;}
        throw new Exception("Stale snapshot accepted");
    }
}
