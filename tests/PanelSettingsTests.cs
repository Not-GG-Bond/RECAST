using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using PSAICanvas;
class PanelSettingsTests {
    static object Get(FillBar bar,string name){return typeof(FillBar).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(bar);}
    static void Call(FillBar bar,string name){typeof(FillBar).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(bar,null);}
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static void AtomicPersistence(string parent){
        string path=Path.Combine(parent,"atomic-state.json");
        var write=typeof(FillBar).GetMethod("AtomicWrite",BindingFlags.NonPublic|BindingFlags.Static);
        for(int i=0;i<50;i++)write.Invoke(null,new object[]{path,"state-"+i});
        Check(File.ReadAllText(path)=="state-49","fifty atomic replacements retain the latest committed state");
        bool rejected=false;
        using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            try{write.Invoke(null,new object[]{path,"must-not-commit"});}
            catch(TargetInvocationException e){rejected=e.InnerException is IOException;}
        }
        Check(rejected && File.ReadAllText(path)=="state-49","a sharing violation preserves the committed state instead of deleting it");
        Check(Directory.GetFiles(parent,"atomic-state.json.*.tmp").Length==0,"failed and successful atomic saves leave no temporary state files");
        write.Invoke(null,new object[]{path,"recovered"});
        Check(File.ReadAllText(path)=="recovered","saving resumes when the external reader releases the state file");
    }
    static void Storage(string parent) {
        string profile=Path.Combine(parent,"storage-"+Guid.NewGuid().ToString("N")),original=Path.Combine(profile,"outputs"),custom=Path.Combine(profile,"自选结果 目录");
        Directory.CreateDirectory(profile);
        var options=new Dictionary<string,object>();
        Check(ResultStorage.Prepare(options,profile)==original && Directory.GetFiles(original).Length==0,"default result folder is writable and leaves no probe files");
        options["outputDirectory"]=custom;string destination=ResultStorage.Prepare(options,profile);
        var legacy=new FillResult{Id="legacy",File="legacy.png",Meta=new Dictionary<string,object>(),Created="fixture"};
        var result=new FillResult{Id="custom",File="custom.png",Meta=new Dictionary<string,object>(),Created="fixture"};
        byte[] png;using(var image=new Bitmap(32,24))using(var stream=new MemoryStream()){image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);png=stream.ToArray();}
        ResultStorage.SavePng(original,original,legacy,png);string saved=ResultStorage.SavePng(original,destination,result,png);
        Check(saved==Path.Combine(custom,"custom.png") && File.Exists(saved) && !File.Exists(Path.Combine(original,"custom.png")),"generation save writes the PNG into the selected Unicode folder without making a default-folder copy");
        options["outputDirectory"]="";
        Check(ResultStorage.DirectoryFor(options,profile)==original && ResultStorage.PathFor(original,result)==saved && ResultStorage.PathFor(original,legacy)==Path.Combine(original,"legacy.png"),"restoring default affects new saves while old and custom results retain their actual locations");
        bool collision=false;try{ResultStorage.SavePng(original,destination,result,new byte[]{1,2,3});}catch(IOException){collision=true;}
        Check(collision && Convert.ToBase64String(File.ReadAllBytes(saved))==Convert.ToBase64String(png) && Directory.GetFiles(custom,"*.tmp").Length==0,"a filename collision preserves the existing image and cleans temporary files");
        File.WriteAllText(Path.Combine(profile,"results.json"),Json.Encode(new[]{legacy,result}));
        File.WriteAllText(Path.Combine(profile,"settings.json"),Json.Encode(new{outputDirectory=Path.Combine(profile,"next folder")}));
        string previous=Environment.GetEnvironmentVariable("PSAICANVAS_DATA_DIR");Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",profile);
        try {
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var host=new FillBar(signal)) {
                Call(host,"LoadData");var restored=(List<FillResult>)Get(host,"results");
                Check(restored.Count==2 && (string)typeof(FillBar).GetMethod("ResultPath",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(host,new object[]{restored[1]})==saved,"real host reload resolves custom and legacy history independently of the newly selected output folder");
            }
        }finally{Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",previous);}
        string offline=custom+" offline";Directory.Move(custom,offline);
        Check(ResultStorage.Keep(original,result) && !File.Exists(ResultStorage.PathFor(original,result)),"disconnected custom directories retain their result history for later reconnection");Directory.Move(offline,custom);
        foreach(string invalid in new[]{"relative","C:relative","\\relative"}){bool rejected=false;try{ResultStorage.Normalize(invalid);}catch(ArgumentException){rejected=true;}Check(rejected,"relative result directory is rejected: "+invalid);}
        options["outputDirectory"]=saved;bool blocked=false;try{ResultStorage.Prepare(options,profile);}catch(IOException){blocked=true;}
        Check(blocked,"a file used as the save directory fails preflight instead of silently falling back");
    }
    [STAThread]static void Main(string[] args){try{
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",folder);
        AtomicPersistence(folder);
        string settings="{\"baseUrl\":\"http://127.0.0.1:1/v1\",\"imageModel\":\"image-test\"}";
        File.WriteAllText(Path.Combine(folder,"settings.json"),settings);
        File.WriteAllText(Path.Combine(folder,"panel.json"),"{\"pinned\":true,\"positioned\":true,\"x\":737,\"y\":1087}");
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset)){
            using(var bar=new FillBar(signal)){Call(bar,"LoadData");Check((bool)Get(bar,"pinned") && (bool)Get(bar,"positioned") && (Point)Get(bar,"offset")==new Point(737,1087),"a newly constructed host restores the fixed position from disk");
                typeof(FillBar).GetField("pinned",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(bar,false);Call(bar,"SavePanelState");}
            using(var reopened=new FillBar(signal)){Call(reopened,"LoadData");Check(!(bool)Get(reopened,"pinned") && (Point)Get(reopened,"offset")==new Point(737,1087),"unlock persists across a new host while preserving the saved position");}
            InterfacePreferences.Set(folder,"ios");
            using(var layout=new FillBar(signal)){
                Call(layout,"LoadData");Call(layout,"ResizeTaskbar");Check(layout.Size==new Size(900,264),"real host defaults to the wider composer without a separate reference drawer");
                InterfacePreferences.Set(folder,"classic");Call(layout,"ResizeTaskbar");Check(layout.Size==new Size(820,100),"classic mode restores its compact width and height without an embedded mention drawer");
                InterfacePreferences.Set(folder,"ios");Call(layout,"ResizeTaskbar");Check(layout.Size==new Size(900,264) && (Point)Get(layout,"offset")==new Point(737,1087),"switching back restores composer geometry and preserves the stored position");
                typeof(FillBar).GetField("composerWidth",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(layout,1320);Call(layout,"ResizeTaskbar");Call(layout,"SavePanelState");
                typeof(FillBar).GetField("composerHeight",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(layout,420);Call(layout,"ResizeTaskbar");Call(layout,"SavePanelState");
                typeof(FillBar).GetField("referencesExpanded",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(layout,true);Call(layout,"ResizeTaskbar");Check(layout.Width==1320,"reference layout changes retain the resized width");
                var expandedSize=layout.Size;var anchor=(Point)Get(layout,"offset");string panelBefore=File.ReadAllText(Path.Combine(folder,"panel.json"));
                // Simulate the temporary upward offset used by an options
                // popup. Saving while it is open must persist the user's
                // normal anchor, and closing the popup must restore the same
                // in-memory point before any later drag/resize save.
                typeof(FillBar).GetField("optionsExpanded",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(layout,true);
                typeof(FillBar).GetField("optionsOffsetDeltaY",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(layout,-100);
                typeof(FillBar).GetField("optionsViewportHeight",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(layout,520);
                typeof(FillBar).GetField("offset",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(layout,new Point(anchor.X,anchor.Y-100));
                Call(layout,"SavePanelState");
                var transientPanel=File.ReadAllText(Path.Combine(folder,"panel.json"));
                Check(transientPanel.Contains("\"y\":"+anchor.Y),"saving with an options popup open writes the normal anchor instead of the temporary upward offset");
                Check((bool)typeof(FillBar).GetMethod("CloseOptionsViewportForWindowAction",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(layout,null),"closing the temporary options viewport reports a state change");
                Check((Point)Get(layout,"offset")==anchor && !(bool)Get(layout,"optionsExpanded") && (int)Get(layout,"optionsOffsetDeltaY")==0 && (int)Get(layout,"optionsViewportHeight")==0,"closing options clears transient geometry and restores the in-memory anchor");
                var rest=typeof(FillBar).GetMethod("SetTaskbarResting",BindingFlags.NonPublic|BindingFlags.Instance);
                rest.Invoke(layout,new object[]{true});Check(layout.Size==TaskbarSizing.RestingSize(layout.DeviceDpi) && layout.Height<100,"unused native taskbar shrinks to a real 500 by 40 logical-pixel window");
                Check((int)Get(layout,"composerWidth")==1320 && (int)Get(layout,"composerHeight")==420 && (Point)Get(layout,"offset")==anchor && File.ReadAllText(Path.Combine(folder,"panel.json"))==panelBefore,"resting never overwrites the user's editing size, anchor or saved placement");
                rest.Invoke(layout,new object[]{false});Check(layout.Size==expandedSize && (Point)Get(layout,"offset")==anchor,"expanding restores the exact previous native size and anchor");
                for(int i=0;i<25;i++){rest.Invoke(layout,new object[]{true});rest.Invoke(layout,new object[]{false});}
                Check(layout.Size==expandedSize && (Point)Get(layout,"offset")==anchor,"repeated rest and restore cycles accumulate no position or size drift");
                typeof(FillBar).GetField("settingsExpanded",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(layout,true);Call(layout,"ResizeTaskbar");rest.Invoke(layout,new object[]{true});Check(!(bool)Get(layout,"taskbarResting") && layout.Height==640,"reading or editing settings cannot be collapsed by inactivity");
                typeof(FillBar).GetField("settingsExpanded",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(layout,false);Call(layout,"ResizeTaskbar");
                InterfacePreferences.Set(folder,"classic");Call(layout,"ResizeTaskbar");InterfacePreferences.Set(folder,"ios");Call(layout,"ResizeTaskbar");Check(layout.Width==1320,"appearance switching preserves the user's composer width");
            }
            using(var restored=new FillBar(signal)){Call(restored,"LoadData");Call(restored,"ResizeTaskbar");Check(restored.Size==new Size(1320,420),"resized width and height survive a new host session");}
            Check(TaskbarSizing.Width(300)==460 && TaskbarSizing.Width(9999)==2560 && TaskbarSizing.Width(1800,1200)==1200,"resizing respects the compact 460-pixel minimum, maximum and available Photoshop width");
            Check(TaskbarSizing.Height(100)==170 && TaskbarSizing.Height(9999)==900 && TaskbarSizing.Height(800,600)==600,"height can shrink to 170 pixels while respecting maximum and available Photoshop space");
            Check(TaskbarSizing.LinkedHeight(900,264,1200)==198 && TaskbarSizing.LinkedHeight(900,264,600)==396,"widening lowers the taskbar and narrowing raises it");
            Check(TaskbarSizing.LinkedHeight(1192,264,1192,-94)==170 && TaskbarSizing.LinkedHeight(900,264,900,-40)==224,"corner adjustment reaches compact height without changing width");
            Check(TaskbarSizing.LinkedHeight(900,264,460,0,360)==360 && TaskbarSizing.LinkedHeight(900,264,900)==264,"linked height respects available space and returns to the original size");
            Check(TaskbarSizing.LinkedHeight(1472,200,1472,-30)==170 && TaskbarSizing.LinkedHeight(1472,170,1100)>170,"the existing wide taskbar can become thinner and still grows when narrowed");
        }
        Check(File.ReadAllText(Path.Combine(folder,"settings.json"))==settings,"saving and reloading taskbar placement never changes API settings");
        Storage(folder);
    }catch(Exception ex){Console.WriteLine("FAIL: "+(ex.InnerException??ex).Message);Environment.ExitCode=1;}}
}
