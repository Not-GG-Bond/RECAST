using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using PSAICanvas;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal static class StabilityChecks {
    static int checks;
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;}
    static void Reject(Action action,string label){try{action();}catch(Exception){checks++;return;}throw new Exception(label);}
    static void Main(string[] args){
        string root=args[0];if(Directory.Exists(root))throw new Exception("Need fresh fixture directory");Directory.CreateDirectory(root);
        var events=new List<string>();string path=Path.Combine(root,"settings.json");
        const string marker="PRIVATE_TEST_MARKER";
        var cfg=new ProfileFile<Map>(path,ProfileData.Settings,FillBar.AtomicWrite,events.Add);
        var settings=cfg.Load(new Map(),ProfileData.RecoverSettings);ModelCatalog.ApplyDefaults(settings);
        settings["remember"]=true;settings["textModel"]=marker;
        Check(!cfg.Blocked && !File.Exists(path),"first run");cfg.SaveChecked(Json.Encode(settings));
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(path+".bak")).Contains(marker),"encrypted checkpoint");
        string original=File.ReadAllText(path);
        Reject(()=>cfg.SaveChecked("{}"),"empty settings");Check(File.ReadAllText(path)==original,"unchanged settings");
        File.WriteAllText(path,"{broken");var restored=cfg.Load(new Map(),ProfileData.RecoverSettings);
        Check(cfg.Recovered && Json.Str(restored,"textModel")==marker && !Json.Bool(restored,"remember") && !Json.Bool(Json.Object(File.ReadAllText(path)),"remember"),"safe settings restore");
        Check(File.ReadAllText(Directory.GetFiles(root,"*.damaged-*").Single())=="{broken","quarantine");
        using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None)){
            cfg.Load(new Map(),ProfileData.RecoverSettings);Check(cfg.Blocked && !cfg.Recovered,"lock does not trigger restore");
        }
        Reject(()=>cfg.SaveChecked(original),"blocked after lock");cfg.Load(new Map(),ProfileData.RecoverSettings);
        string key=Path.Combine(root,"credential.bin");File.WriteAllBytes(key,new byte[]{1,2,3});
        Reject(()=>ApiSettingsPersistence.Save(root,settings,new Map(settings),"old",marker,true,t=>{throw new IOException(marker);}),"failed commit");
        Check(File.ReadAllBytes(key).SequenceEqual(new byte[]{1,2,3}),"credential rollback");
        using(File.Open(path+".bak",FileMode.Open,FileAccess.Read,FileShare.None)){
            cfg.SaveChecked(original);Check(File.ReadAllText(path)==original && events.Any(e=>e.Contains("backup-failed")),"backup failure after commit");
        }
        File.WriteAllText(path,"null");File.WriteAllText(path+".bak","broken");cfg.Load(new Map(),ProfileData.RecoverSettings);
        Check(cfg.Blocked && File.ReadAllText(path)=="null","two damaged copies");
        string history=Path.Combine(root,"results.json");
        var store=new ProfileFile<List<FillResult>>(history,ProfileData.History,FillBar.AtomicWrite,events.Add,x=>x.Count==0);
        File.WriteAllText(history,"[]");store.Load(new List<FillResult>(),ProfileData.RecoverHistory);Check(!store.Blocked,"legacy empty history");
        var row=new FillResult{Id="one",File="one.png",Pending=true,Meta=new Map{{"docId",1},{"docName","original"}},Prompt=marker};
        var rows=new List<FillResult>{row};store.Save(rows);
        Reject(()=>store.Save(new List<FillResult>()),"empty overwrite");Check(ProfileData.History(File.ReadAllText(history)).Single().Pending,"normal pending preserved");
        foreach(string broken in new[]{"[]","null","[null]","[{}]","["}){
            File.WriteAllText(history,broken);var recovered=store.Load(new List<FillResult>(),ProfileData.RecoverHistory);
            Check(store.Recovered && recovered.Single().Prompt==marker && !recovered[0].Pending && PendingPlacement.Detached(recovered[0]),"restore without replay "+broken);
        }
        File.Delete(history);Check(store.Load(new List<FillResult>(),ProfileData.RecoverHistory).Count==1,"missing primary");
        InterfacePreferences.Set(root,"classic");InterfacePreferences.SetTheme(root,"light");File.WriteAllText(Path.Combine(root,"interface.json"),"{}");
        Check(InterfacePreferences.Get(root)=="classic" && InterfacePreferences.GetTheme(root)=="light","appearance recovery");
        string log=SafeLog.Normalization(marker,marker,new Map{{"error",marker},{"mime","data:image/png;base64,"+marker},{"width",3},{"height",marker},{"apiKey",marker}});
        Check(log.Contains("width") && !log.Contains(marker) && !SafeLog.Error(new IOException(marker)).Contains(marker) && !events.Any(e=>e.Contains(marker)),"safe log");
        foreach(string ext in new[]{"jpg","png","webp"}){
            byte[] bytes=new byte[4097];new Random(3).NextBytes(bytes);
            byte[] header=ext=="png"?new byte[]{137,80,78,71}:ext=="jpg"?new byte[]{255,216,255}:Encoding.ASCII.GetBytes("RIFF0000WEBP");header.CopyTo(bytes,0);
            string url=ApiClient.ReferenceUrl(bytes);Check(ApiClient.ReferenceBytes(url).SequenceEqual(bytes),"roundtrip "+ext);
            string patch=Path.Combine(root,ext+".png");string file=ResultStorage.SaveOriginal(patch,url);
            Check(file.EndsWith("."+ext) && File.ReadAllBytes(Path.Combine(root,file)).SequenceEqual(bytes),"original "+ext);
            ApiClient.ValidateReferenceFile(Path.Combine(root,file));
            Reject(()=>ApiClient.ValidateReferenceImage("data:image/"+(ext=="png"?"jpeg":"png")+";base64,"+Convert.ToBase64String(bytes)),"mime mismatch");
        }
        Reject(()=>ApiClient.DataUrl(new byte[11]),"truncated");Reject(()=>ApiClient.DataUrl(new byte[12]),"invalid signature");
        using(var bitmap=new System.Drawing.Bitmap(64,48))using(var output=new MemoryStream()){
            bitmap.SetPixel(3,4,System.Drawing.Color.Red);bitmap.Save(output,System.Drawing.Imaging.ImageFormat.Png);
            var png=output.ToArray();string url=ApiClient.ReferenceUrl(png);string patch=Path.Combine(root,"test.png");File.WriteAllBytes(patch,png);
            var raw=ResultStorage.OriginalBytes(url);string file=ResultStorage.SaveOriginalBytes(patch,raw);
            var evidence=ResultStorage.SaveColorStages(patch,url,null,"none",false,"",raw);
            Check(Json.Str((Map)evidence["raw"],"status")=="saved" && File.ReadAllBytes(Path.Combine(root,file)).SequenceEqual(png),"PNG raw evidence");
            using(var image=new System.Drawing.Bitmap(Path.Combine(root,file)))Check(image.Width==64 && image.Height==48 && image.GetPixel(3,4).ToArgb()==System.Drawing.Color.Red.ToArgb(),"PNG dimensions and pixel");
        }
        string tooLarge=Path.Combine(root,"too-large");using(var f=File.Create(tooLarge)){f.Write(new byte[]{255,216,255,0,0,0,0,0,0,0,0,0},0,12);f.SetLength(50L*1024*1024+1);}
        Reject(()=>ApiClient.ValidateReferenceFile(tooLarge),"50 MB");
        byte[] overFormerLimit=new byte[1024];overFormerLimit[0]=0x89;overFormerLimit[1]=0x50;overFormerLimit[2]=0x4e;overFormerLimit[3]=0x47;
        Check(ApiClient.ReferenceUrl(overFormerLimit).Length>0,"reference URL remains accepted without the former 30 MB gate");
        Check(ApiClient.ValidateReferenceImage(ApiClient.ReferenceUrl(overFormerLimit))==overFormerLimit.Length,"encoded reference remains accepted without the former 30 MB gate");
        string big=Path.Combine(root,"large");using(var f=File.Create(big)){f.Write(overFormerLimit,0,12);f.SetLength(30L*1024*1024+1);}ApiClient.ValidateReferenceFile(big);
        Console.WriteLine("Passed: "+checks+" offline checks");
    }
}
