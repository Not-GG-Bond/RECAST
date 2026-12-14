using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using PSAICanvas;
class SnapshotVisualTests {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    static object Run(string script,bool shield=false){try{return typeof(Photoshop).GetMethod(shield?"RunWithoutRedraw":"Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    static void Main(string[] args){try{Test(args);}catch(Exception ex){Console.WriteLine("FAIL: "+ex.Message);Environment.Exit(1);}}
    static void Test(string[] args){
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);string sessionFile=Path.Combine(folder,"snapshot-visual-session.json");
        string mode=args.Length>1?args[1]:"prepare";
        if(mode=="prepare"){
            var session=Run("var old=app.documents.length?app.activeDocument.id:0,d=app.documents.add(UnitValue(960,'px'),UnitValue(600,'px'),72,'AI Fill snapshot shield VISUAL TEST',NewDocumentMode.RGB,DocumentFill.WHITE),c=new SolidColor();c.rgb.red=70;c.rgb.green=120;c.rgb.blue=170;d.selection.selectAll();d.selection.fill(c);d.selection.select([[270,160],[690,160],[690,440],[270,440]]);return {original:old,test:d.id};",true);File.WriteAllText(sessionFile,Json.Encode(session));Console.WriteLine("Isolated blue visual fixture prepared.");return;
        }
        var s=Json.Object(File.ReadAllText(sessionFile));
        if(mode=="cleanup"){
            Run("var s="+Json.Encode(s)+",current=app.documents.length?app.activeDocument.id:0;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.test){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}var restore=current===s.test?s.original:current;for(var j=0;j<app.documents.length;j++)if(app.documents[j].id===restore){app.activeDocument=app.documents[j];break;}return true;");Console.WriteLine("Visual test fixture closed; user document restored.");return;
        }
        if(mode!="run")throw new Exception("Unknown visual test mode");
        Console.WriteLine("Starting isolated black-frame probe.");
        Run("if(!app.documents.length || app.activeDocument.id!=="+s["test"]+")throw new Error('Select the isolated visual test document first');var source=app.activeDocument,copy=null,dialogs=app.displayDialogs;try{app.displayDialogs=DialogModes.NO;copy=source.duplicate('AI Fill shield black-frame probe',true);copy.selection.selectAll();var c=new SolidColor();c.rgb.red=0;c.rgb.green=0;c.rgb.blue=0;copy.selection.fill(c);app.refresh();$.sleep(7000);}finally{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument=source;app.displayDialogs=dialogs;}return true;",true);
        Console.WriteLine("PASS: guarded snapshot completed and restored the blue source document.");
    }
}
