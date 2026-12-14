using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Security.Cryptography;

namespace PSAICanvas {
public static class ResultStorage {
    public static string Normalize(string directory) {
        directory=(directory??"").Trim();
        if(directory.Length==0)return "";
        // A drive-relative path depends on the process working directory.
        if(!Path.IsPathRooted(directory) || Path.GetPathRoot(directory).Length<3)
            throw new ArgumentException("请选择完整的结果保存目录，例如 D:\\RECAST 结果。");
        return Path.GetFullPath(directory);
    }
    public static string DirectoryFor(IDictionary<string,object> settings,string profile) {
        string directory=Normalize(Json.Str(settings,"outputDirectory"));
        return directory.Length==0?Path.Combine(profile,"outputs"):directory;
    }
    public static string Prepare(IDictionary<string,object> settings,string profile) {
        string directory=DirectoryFor(settings,profile);
        try {
            Directory.CreateDirectory(directory);
            string probe=Path.Combine(directory,".recast-write-"+Guid.NewGuid().ToString("N")+".tmp");
            using(var stream=new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose))stream.WriteByte(0);
        }catch(Exception ex) {
            if(!(ex is IOException) && !(ex is UnauthorizedAccessException))throw;
            throw new IOException("结果目录无法写入，请重新选择可用目录："+directory,ex);
        }
        return directory;
    }
    public static string PathFor(string defaultDirectory,FillResult result) {
        if(result==null || string.IsNullOrEmpty(result.File) || Path.GetFileName(result.File)!=result.File || result.File.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || result.File=="." || result.File=="..")
            throw new ArgumentException("生成结果文件名无效。");
        string directory=Normalize(result.OutputDirectory);
        return Path.Combine(directory.Length==0?defaultDirectory:directory,result.File);
    }
    public static bool Keep(string defaultDirectory,FillResult result) {
        try {
            string file=PathFor(defaultDirectory,result);
            // Keep external-drive history while its directory is disconnected.
            return !string.IsNullOrEmpty(result.OutputDirectory) || File.Exists(file);
        }catch(ArgumentException){return false;}
        catch(NotSupportedException){return false;}
    }
    public static string SavePng(string defaultDirectory,string directory,FillResult result,byte[] png) {
        directory=Normalize(directory);
        if(directory.Length==0)directory=defaultDirectory;
        result.OutputDirectory=string.Equals(directory,defaultDirectory,StringComparison.OrdinalIgnoreCase)?null:directory;
        string file=PathFor(defaultDirectory,result),temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {File.WriteAllBytes(temporary,png);File.Move(temporary,file);}
        finally {if(File.Exists(temporary))File.Delete(temporary);}
        return file;
    }
    public static string SaveOriginal(string patchPath,string data) {
        // Keep the model's original bytes/resolution separate from the
        // document-grid placement patch. Never encode or resize this file.
        return SaveOriginalBytes(patchPath,OriginalBytes(data));
    }
    internal static byte[] OriginalBytes(string data){return Convert.FromBase64String(data.Substring(data.IndexOf(',')+1));}
    internal static string SaveOriginalBytes(string patchPath,byte[] bytes){
        string actual=ApiClient.ImageMime(bytes);
        string extension=actual=="image/jpeg"?".jpg":actual=="image/webp"?".webp":".png";
        string file=Path.Combine(Path.GetDirectoryName(patchPath),Path.GetFileNameWithoutExtension(patchPath)+"-original"+extension);
        string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {File.WriteAllBytes(temporary,bytes);File.Move(temporary,file);}
        finally {if(File.Exists(temporary))File.Delete(temporary);}
        return Path.GetFileName(file);
    }
    // Optional diagnostics run on the host worker after the final PNG exists,
    // outside Photoshop/redraw/bridge locks. Each stage fails independently;
    // a full disk or damaged auxiliary payload must not lose a usable result.
    public static Dictionary<string,object> SaveColorStages(string patchPath,string raw,Dictionary<string,object> stage,string presetId,bool presetApplied,string presetPath,byte[] rawOriginal=null) {
        var clock=Stopwatch.StartNew();
        var evidence=new Dictionary<string,object>{{"version",1},{"beforePresetBoundary","post-geometry-and-verified-cast; pre-LUT-and-final-alpha"},{"presetId",presetId},{"presetApplied",presetApplied}};
        evidence["raw"]=EvidenceStage(delegate {
            byte[] bytes=rawOriginal??DataBytes(raw);string actual=ApiClient.ImageMime(bytes);
            string ext=actual=="image/jpeg"?".jpg":actual=="image/webp"?".webp":".png";
            return WriteEvidence(StagePath(patchPath,"-original"+ext),bytes);
        });
        evidence["beforePreset"]=EvidenceStage(delegate {
            if(stage==null || Json.Str(stage,"beforePreset").Length==0)
                return new Dictionary<string,object>{{"status","unavailable"},{"reason",stage==null?"no-stage-received":Json.Str(stage,"error","before-preset-encoding-failed")}};
            string data=Json.Str(stage,"beforePreset");
            if(!data.StartsWith("data:image/png;base64,",StringComparison.Ordinal))throw new FormatException("Invalid diagnostic PNG");
            byte[] bytes=DataBytes(data);
            if(bytes.Length<33 || bytes[0]!=137 || bytes[1]!=80 || bytes[2]!=78 || bytes[3]!=71 || bytes[4]!=13 || bytes[5]!=10 || bytes[6]!=26 || bytes[7]!=10 || bytes[12]!=73 || bytes[13]!=72 || bytes[14]!=68 || bytes[15]!=82)throw new FormatException("Invalid diagnostic PNG");
            int width=PngDimension(bytes,16),height=PngDimension(bytes,20);
            var saved=WriteEvidence(StagePath(patchPath,"-before-preset.png"),bytes);
            saved["width"]=width;saved["height"]=height;return saved;
        });
        evidence["final"]=EvidenceStage(()=>DescribeEvidence(patchPath));
        if(presetApplied)evidence["preset"]=EvidenceStage(()=>DescribeEvidence(presetPath));
        if(stage!=null && stage.ContainsKey("encodingMilliseconds"))evidence["encodingMilliseconds"]=stage["encodingMilliseconds"];
        evidence["persistenceMilliseconds"]=clock.ElapsedMilliseconds;
        return evidence;
    }
    static string StagePath(string patchPath,string suffix){return Path.Combine(Path.GetDirectoryName(patchPath),Path.GetFileNameWithoutExtension(patchPath)+suffix);}
    static int PngDimension(byte[] b,int i){int v=(b[i]<<24)|(b[i+1]<<16)|(b[i+2]<<8)|b[i+3];if(v<=0 || v>32767)throw new FormatException("Invalid diagnostic dimensions");return v;}
    static byte[] DataBytes(string data){
        if(string.IsNullOrEmpty(data) || !data.StartsWith("data:image/",StringComparison.Ordinal) || data.IndexOf(";base64,",StringComparison.Ordinal)<0)throw new FormatException("Invalid image data");
        return Convert.FromBase64String(data.Substring(data.IndexOf(',')+1));
    }
    static Dictionary<string,object> EvidenceStage(Func<Dictionary<string,object>> save){
        try{return save();}
        catch(Exception ex){
            if(!(ex is IOException) && !(ex is UnauthorizedAccessException) && !(ex is FormatException) && !(ex is ArgumentException) && !(ex is NotSupportedException))throw;
            // No raw payload, settings, credentials or full filesystem paths.
            return new Dictionary<string,object>{{"status","unavailable"},{"errorType",ex.GetType().Name}};
        }
    }
    static string EvidenceHash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
    static Dictionary<string,object> DescribeEvidence(string path){
        using(var input=File.OpenRead(path))using(var sha=SHA256.Create())
            return new Dictionary<string,object>{{"status","saved"},{"file",Path.GetFileName(path)},{"bytes",input.Length},{"sha256",BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant()}};
    }
    static Dictionary<string,object> WriteEvidence(string path,byte[] bytes){
        string hash=EvidenceHash(bytes);
        if(!File.Exists(path)){
            string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllBytes(temporary,bytes);File.Move(temporary,path);}
            finally{try{if(File.Exists(temporary))File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        var saved=DescribeEvidence(path);
        if((string)saved["sha256"]!=hash)throw new IOException("Diagnostic filename collision");
        return saved;
    }
}
}
