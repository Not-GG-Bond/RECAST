using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using PSAICanvas;
class ColorIntegrationTests {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    static object Run(string script){try{return typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    static void Check(bool v,string name){if(!v)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);}
    static void Main(string[] args){try{Test(args);}catch(Exception ex){Console.WriteLine(ex.GetType().Name+": "+ex.Message);Environment.Exit(1);}}
    static void Test(string[] args){
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);string sessionFile=Path.Combine(folder,"color-ui-session.json");
        if(args.Length>1 && args[1]=="cleanup"){
            var s=Json.Object(File.ReadAllText(sessionFile));Run("var s="+Json.Encode(s)+",current=app.documents.length?app.activeDocument.id:0;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.test){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}var restore=current===s.test?s.original:current;for(var j=0;j<app.documents.length;j++)if(app.documents[j].id===restore){app.activeDocument=app.documents[j];break;}return true;");return;
        }
        uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);
        for(int i=0;i<30 && System.Diagnostics.Process.GetProcessById((int)pid).ProcessName=="Photoshop";i++){if(i==0)Console.WriteLine("Waiting for Photoshop to leave the foreground (up to 30 seconds).");System.Threading.Thread.Sleep(1000);GetWindowThreadProcessId(GetForegroundWindow(),out pid);}
        Check(System.Diagnostics.Process.GetProcessById((int)pid).ProcessName!="Photoshop","Photoshop is not the foreground application");
        if(args.Length>1 && args[1]=="ui"){
            var s=Run("var old=app.documents.length?app.activeDocument.id:0;var doc=app.documents.add(UnitValue(960,'px'),UnitValue(600,'px'),72,'AI Fill selection and typing TEST',NewDocumentMode.RGB,DocumentFill.WHITE);var color=new SolidColor();color.rgb.red=70;color.rgb.green=120;color.rgb.blue=170;doc.selection.select([[100,100],[860,100],[860,500],[100,500]]);doc.selection.fill(color);doc.selection.select([[270,160],[690,160],[690,440],[270,440]]);return {original:old,test:doc.id};");File.WriteAllText(sessionFile,Json.Encode(s));Console.WriteLine("Isolated UI fixture ready; run cleanup after visual verification.");return;
        }
        string file=Path.Combine(folder,"srgb-reference.png");
        using(var image=new Bitmap(96,96))using(var memory=new MemoryStream()){using(var g=Graphics.FromImage(image))g.Clear(Color.FromArgb(190,80,65));image.Save(memory,ImageFormat.Png);File.WriteAllBytes(file,PngColorProfile.AsSrgb(memory.ToArray()));}
        var session=(Dictionary<string,object>)Run("var old=app.documents.length?app.activeDocument.id:0;var doc=app.documents.add(UnitValue(96,'px'),UnitValue(96,'px'),72,'AI Fill color regression',NewDocumentMode.RGB,DocumentFill.WHITE);return {original:old,test:doc.id};");
        try {
            var expected=(Dictionary<string,object>)Run("var target=app.activeDocument,reference=null,stage='convert destination';try{target.convertProfile('Adobe RGB (1998)',Intent.RELATIVECOLORIMETRIC,true,true);stage='open PNG';reference=app.open(new File("+Json.Encode(file)+"));stage='read PNG profile';var profile=reference.colorProfileName;stage='convert reference';reference.convertProfile('Adobe RGB (1998)',Intent.RELATIVECOLORIMETRIC,true,true);stage='sample reference';var c=reference.colorSamplers.add([UnitValue(8,'px'),UnitValue(8,'px')]).color.rgb;return {profile:profile,r:c.red,g:c.green,b:c.blue};}catch(e){throw new Error(stage+': '+e.message);}finally{if(reference)reference.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument=target;}");
            Check(Json.Str(expected,"profile")=="sRGB IEC61966-2.1","Photoshop recognizes explicit sRGB PNG profile");
            var meta=(Dictionary<string,object>)Run("var d=app.activeDocument;return {docId:d.id,docName:d.name,docWidth:96,docHeight:96,bounds:[0,0,96,96]};");
            FillCapture.Place(file,meta);
            var actual=(Dictionary<string,object>)Run("var d=app.activeDocument,c=d.colorSamplers.add([UnitValue(8,'px'),UnitValue(8,'px')]).color.rgb;return {r:c.red,g:c.green,b:c.blue};");
            Check(Math.Abs(Convert.ToDouble(actual["r"])-Convert.ToDouble(expected["r"]))<=1 && Math.Abs(Convert.ToDouble(actual["g"])-Convert.ToDouble(expected["g"]))<=1 && Math.Abs(Convert.ToDouble(actual["b"])-Convert.ToDouble(expected["b"]))<=1,"sRGB result placed into Adobe RGB matches Photoshop's native profile conversion");
        }finally{
            Run("var s="+Json.Encode(session)+",current=app.documents.length?app.activeDocument.id:0;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.test){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}var restore=current===s.test?s.original:current;for(var j=0;j<app.documents.length;j++)if(app.documents[j].id===restore){app.activeDocument=app.documents[j];break;}return true;");
        }
    }
}
