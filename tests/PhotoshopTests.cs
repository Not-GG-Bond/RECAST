using System;
using System.Collections.Generic;
using System.Collections;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Linq;
using PSAICanvas;
class PhotoshopTests {
    static object Run(string script) { return typeof(Photoshop).GetMethod("Run",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[] { script }); }
    static void Assert(bool value,string name) { if(!value)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name); }
    static void Main(string[] args) {
        try { MainCore(args); }
        catch(Exception ex) { while(ex.InnerException!=null)ex=ex.InnerException;Console.WriteLine(ex.GetType().Name+": "+ex.Message);Environment.Exit(1); }
    }
    static void MainCore(string[] args) {
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
        string session=Path.Combine(folder,"ps-session.json");
        if(args.Length>1 && args[1]=="cleanup") {
            var info=Json.Object(File.ReadAllText(session));
            Run("var info="+Json.Encode(info)+";for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===info.testId && app.documents[i].name===info.testName){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}for(var j=0;j<app.documents.length;j++)if(app.documents[j].id===info.originalId){app.activeDocument=app.documents[j];break;}return true;");
            Console.WriteLine("Test document closed; original active document restored.");return;
        }
        string source=Path.Combine(folder,"AI Canvas integration test.png");
        using(var image=new Bitmap(320,240)) { using(var g=Graphics.FromImage(image)) { g.Clear(Color.FromArgb(45,39,67));g.FillRectangle(Brushes.MediumPurple,80,60,160,120);g.DrawString("LOCAL TEST",SystemFonts.DefaultFont,Brushes.White,110,110); }image.Save(source,System.Drawing.Imaging.ImageFormat.Png); }
        var record=(Dictionary<string,object>)Run("var originalId=app.documents.length?app.activeDocument.id:0;var doc=app.open(new File("+Json.Encode(source)+"));return {originalId:originalId,testId:doc.id,testName:doc.name};");
        File.WriteAllText(session,Json.Encode(record));
        var whole=Photoshop.Capture(folder);var meta=(Dictionary<string,object>)whole["meta"];
        Assert(Convert.ToInt32(meta["width"])==320 && Convert.ToInt32(meta["height"])==240,"capture composite without changing original");
        Assert(!Convert.ToBoolean(meta["selection"]),"whole-document metadata");
        Run("app.activeDocument.selection.select([[32,24],[288,24],[288,216],[32,216]]);return true;");
        var selection=Photoshop.Capture(folder);meta=(Dictionary<string,object>)selection["meta"];
        Assert(Convert.ToInt32(meta["width"])==256 && Convert.ToInt32(meta["height"])==192 && Convert.ToBoolean(meta["selection"]),"capture selection bounding rectangle");
        int before=Convert.ToInt32(Run("return app.activeDocument.layers.length;"));
        Photoshop.Place((string)selection["dataUrl"],meta,folder);
        int after=Convert.ToInt32(Run("return app.activeDocument.layers.length;"));
        Assert(after==before+1,"return result as independent layer");
        var bounds=((IEnumerable)Run("var b=app.activeDocument.activeLayer.bounds;return [b[0].as('px'),b[1].as('px'),b[2].as('px'),b[3].as('px')];")).Cast<object>().ToArray();
        Assert(Math.Abs(Convert.ToDouble(bounds[0])-32)<1 && Math.Abs(Convert.ToDouble(bounds[1])-24)<1,"returned image aligned with original selection");
        Run("app.activeDocument.selection.deselect();return true;");
        Console.WriteLine("Test document remains open for UI verification. Run cleanup after finishing.");
    }
}
