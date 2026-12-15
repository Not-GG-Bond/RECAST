using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace PSAICanvas {
// Explicit user-authored Photoshop adjustments. No reference-based color fit.
public static class ColorPreset {
    public const string Id="user-color-20261027-v1";
    public static string Selected(IDictionary<string,object> settings) {
        string value=Json.Str(settings,"colorPreset","none");
        if(value!="none" && value!=Id)throw new Exception("无效的调色预设，请重新选择。");
        return value;
    }
    public static bool Required(IDictionary<string,object> meta) {return Selected(meta)==Id && !Json.Bool(meta,"colorPresetApplied");}
    public static void ApplyFile(string path) {ApplyFile(path,0);}
    internal static void ApplyFile(string path,int expectedDocument) {
        path=Path.GetFullPath(path);
        if(!File.Exists(path) || !path.EndsWith(".png",StringComparison.OrdinalIgnoreCase))throw new Exception("预设需要已保存的 PNG 结果。");
        var definition=Json.Object(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"presets","user-color.json")));
        if(Json.Str(definition,"id")!=Id || Json.Array(definition,"adjustments").Length!=3)throw new Exception("调色预设文件不完整，请重新安装插件。");
        string originals=Path.Combine(Path.GetDirectoryName(path),".recast-originals");Directory.CreateDirectory(originals);
        string original=Path.Combine(originals,Path.GetFileName(path)),temporary=path+".preset-"+Guid.NewGuid().ToString("N")+".png";
        // A durable ungraded source makes recovery idempotent if the app exits
        // between replacing the PNG and persisting colorPresetApplied.
        if(!File.Exists(original)) {
            string copying=original+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.Copy(path,copying);File.Move(copying,original);}finally{if(File.Exists(copying))File.Delete(copying);}
        }
        string script="var expectedDocument="+expectedDocument+",input="+Json.Encode(original)+",output="+Json.Encode(temporary)+",preset="+Json.Encode(definition)+";\n"+@"
var previous=app.documents.length?app.activeDocument:null,copy=null,dialogs=app.displayDialogs;
if(expectedDocument && (!previous || previous.id!==expectedDocument))return false;
function sid(value){return stringIDToTypeID(value);}
function fromHex(value){var text='';if(value.length%2)throw new Error('Invalid preset data');for(var i=0;i<value.length;i+=2)text+=String.fromCharCode(parseInt(value.substr(i,2),16));var d=new ActionDescriptor();d.fromStream(text);return d;}
try {
 app.displayDialogs=DialogModes.NO;copy=app.open(new File(input));
 if(copy.mode!==DocumentMode.RGB)throw new Error('Preset input must be RGB');
 for(var i=0;i<preset.adjustments.length;i++) {
  var item=preset.adjustments[i],make=new ActionDescriptor(),ref=new ActionReference(),layer=new ActionDescriptor();
  ref.putClass(sid('adjustmentLayer'));make.putReference(sid('null'),ref);
  layer.putString(sid('name'),'RECAST preset '+item.objectClass);layer.putObject(sid('type'),sid(item.objectClass),fromHex(item.descriptorHex));
  make.putObject(sid('using'),sid('adjustmentLayer'),layer);executeAction(sid('make'),make,DialogModes.NO);copy.activeLayer.grouped=true;
  if(item.objectClass==='vibrance') {
   var check=new ActionReference();check.putIdentifier(sid('layer'),copy.activeLayer.id);var actual=executeActionGet(check).getList(sid('adjustment')).getObjectValue(0);
   if(!actual.hasKey(sid('temperature')) || actual.getInteger(sid('temperature'))!==2 || actual.getInteger(sid('tint'))!==-2 || actual.getInteger(sid('vibrance'))!==-6 || actual.getBoolean(sid('useLegacy')))throw new Error('This Photoshop version cannot apply the supplied color and vibrance preset');
  }
 }
 var options=new PNGSaveOptions();options.compression=4;copy.saveAs(new File(output),options,true,Extension.LOWERCASE);
 return true;
} finally {
 try{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);}finally{try{if(previous)app.activeDocument=previous;}finally{app.displayDialogs=dialogs;}}
}";
        try {
            try{object applied=typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script});
                if(applied is bool && !(bool)applied)throw new OperationCanceledException();}
            catch(TargetInvocationException ex){throw ex.InnerException??ex;}
            byte[] png=PngColorProfile.AsSrgb(File.ReadAllBytes(temporary));File.WriteAllBytes(temporary,png);
            File.Replace(temporary,path,null);
        } finally {if(File.Exists(temporary))File.Delete(temporary);}
    }
}
}
