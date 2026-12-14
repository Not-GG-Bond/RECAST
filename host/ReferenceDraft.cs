using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

namespace PSAICanvas {
public static class ReferenceDraft {
    static object[] Normalize(IDictionary<string,object> data) {
        return ReferenceInput.Read(data).Select(r=>{
            byte[] bytes=Convert.FromBase64String(r.DataUrl.Substring(r.DataUrl.IndexOf(',')+1));
            using(var stream=new MemoryStream(bytes))using(var image=Image.FromStream(stream))
                return (object)new{name=r.Name,dataUrl=r.DataUrl,role=r.Role,note=r.Note,mentionId=r.MentionId,source=r.Source,width=image.Width,height=image.Height,bytes=bytes.Length};
        }).ToArray();
    }
    public static object[] Load(string folder) {
        try{return Normalize(Json.Object(File.ReadAllText(Path.Combine(folder,"references.json"))));}
        catch(Exception){return new object[0];}
    }
    public static void Save(string folder,Dictionary<string,object> data) {
        // No prompt is needed for this local attachment checkpoint.
        var references=Normalize(new Dictionary<string,object>{{"references",Json.Array(data,"references")}});
        string file=Path.Combine(folder,"references.json"),temp=file+".tmp";
        File.WriteAllText(temp,Json.Encode(new{references=references}),Encoding.UTF8);
        if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
    }
}
}
