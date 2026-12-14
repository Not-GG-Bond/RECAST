using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PSAICanvas {
// One explicit active baseline, not "most recent session" discovery. Local
// storage cannot create it. A tombstone prevents an old update draft reviving
// a baseline after leaving the skill or beginning a failed new capture.
public static class MoveRepairCheckpoint {
    public const string FileName="move-repair-active.json";
    static void Write(string profile,object value){
        Directory.CreateDirectory(profile);string file=Path.Combine(profile,FileName),temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,Json.Encode(value),new UTF8Encoding(false));Json.CommitFile(temp,file);}
        finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
    }
    public static void Clear(string profile){Write(profile,new{schema=1,workflow="",id="",updatedAt=DateTime.UtcNow.ToString("o")});}
    public static void Save(string profile,MoveRepairSession session,string photoshopSession){
        var verified=MoveRepairSession.ResumeUnsubmitted(profile,session.Id,photoshopSession);
        Write(profile,new{schema=1,workflow=MoveRepairSession.WorkflowId,id=verified.Id,photoshopSession=photoshopSession,updatedAt=DateTime.UtcNow.ToString("o")});
    }
    public static MoveRepairSession Restore(string profile,Dictionary<string,object> draft,string photoshopSession){
        if(draft==null || Json.Str(draft,"workflow")!=MoveRepairSession.WorkflowId)return null;
        string file=Path.Combine(profile,FileName);if(!File.Exists(file))return null;
        if(new FileInfo(file).Length>8192)throw new InvalidDataException("移动修复续接记录过大。");
        var value=Json.Object(File.ReadAllText(file));string id=Json.Str(value,"id");
        if(Json.Str(value,"schema")!="1" || Json.Str(value,"workflow")!=MoveRepairSession.WorkflowId || id!=Json.Str(draft,"moveRepairSession") || Json.Str(value,"photoshopSession")!=photoshopSession)return null;
        return MoveRepairSession.ResumeUnsubmitted(profile,id,photoshopSession);
    }
}
}
