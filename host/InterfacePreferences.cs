using System;
using System.IO;
using System.Collections.Generic;

namespace PSAICanvas {
public static class InterfacePreferences {
    static readonly object gate=new object();
    static Dictionary<string,object> Parse(string text){
        var data=Json.Object(text);
        if(data==null || (!data.ContainsKey("appearance") && !data.ContainsKey("theme")))throw new InvalidDataException();
        string appearance=Json.Str(data,"appearance","ios"),theme=Json.Str(data,"theme","dark");
        if((appearance!="ios" && appearance!="classic") || (theme!="light" && theme!="dark"))throw new InvalidDataException();
        return data;
    }
    static Dictionary<string,object> Read(string folder,string key=null,string value=null) {
        string file=Path.Combine(folder,"interface.json");
        if(key==null && !File.Exists(file) && !File.Exists(file+".bak"))return new Dictionary<string,object>();
        if(key!=null)Directory.CreateDirectory(folder);
        var store=new ProfileFile<Dictionary<string,object>>(file,Parse,FillBar.AtomicWrite,message=>System.Diagnostics.Trace.TraceWarning(message));
        var data=store.Load(new Dictionary<string,object>(),restored=>{});
        if(key!=null){data[key]=value;store.Save(data);}
        return data;
    }
    public static string Get(string folder) {
        lock(gate)return Json.Str(Read(folder),"appearance")=="classic"?"classic":"ios";
    }
    public static string GetTheme(string folder) {
        lock(gate)return Json.Str(Read(folder),"theme")=="light"?"light":"dark";
    }
    public static string Set(string folder,string value) {
        if(value!="ios" && value!="classic")throw new Exception("无效的界面外观。");
        lock(gate)Read(folder,"appearance",value);
        return value;
    }
    public static string SetTheme(string folder,string value) {
        if(value!="light" && value!="dark")throw new Exception("无效的明暗外观。");
        lock(gate)Read(folder,"theme",value);
        return value;
    }
}
}
