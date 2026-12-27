using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Diagnostics;

namespace PSAICanvas {
public sealed class PhotoshopBusyException : Exception {
    public PhotoshopBusyException(Exception cause) : base("Photoshop 正在裁剪、变换或等待对话框确认。",cause) { }
}
// A lost acknowledgement is not evidence that Photoshop rejected the write.
internal sealed class PhotoshopOutcomeUnknownException : Exception {
    internal PhotoshopOutcomeUnknownException() : base("Photoshop 未返回有效的执行结果，本次执行状态无法确认，请检查画面后再操作。") { }
}
public static partial class Photoshop {
    internal static int PlacementId(object value){
        if(!(value is int) || (int)value<=0)throw new PhotoshopOutcomeUnknownException();
        return (int)value;
    }
    [StructLayout(LayoutKind.Sequential)]struct LastInput { public uint Size,Time; }
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
    static string Quote(string value) { return Json.Encode(value).Replace("\u2028","\\u2028").Replace("\u2029","\\u2029"); }
    internal static bool IsRejectedCall(COMException error) {
        if(error==null)return false;
        uint code=unchecked((uint)error.ErrorCode);
        return code==0x80010001 || code==0x8001010A;
    }
    internal static object DecodeResponse(string output) {
        if(string.IsNullOrWhiteSpace(output))throw new PhotoshopOutcomeUnknownException();
        Dictionary<string,object> response;
        try { response=Json.Object(output); }
        // Parser diagnostics may echo script output. Do not expose the raw
        // response, or imply that an ambiguously executed script is safe to retry.
        catch(ArgumentException){throw new PhotoshopOutcomeUnknownException();}
        catch(InvalidOperationException){throw new PhotoshopOutcomeUnknownException();}
        object success,value;
        if(response==null || !response.TryGetValue("ok",out success) || !(success is bool))throw new PhotoshopOutcomeUnknownException();
        if(!(bool)success) {
            object error;
            if(!response.TryGetValue("error",out error) || !(error is string) || string.IsNullOrWhiteSpace((string)error))throw new PhotoshopOutcomeUnknownException();
            throw new Exception((string)error);
        }
        if(!response.TryGetValue("value",out value))throw new PhotoshopOutcomeUnknownException();
        return value;
    }
    // Verify mouse ownership again after COM binding, before dispatching a script.
    internal static string InspectCanvasState(IntPtr expected,Func<bool> current) {
        // Reuse the existing hover read. No idle PS polling or layer-tree scan.
        return InspectIndicator(expected,current,@"(function(){
 if(!app.documents.length)return '--';var d=app.activeDocument,s='0';try{if(d.selection.bounds)s='1';}catch(e){}
 s+=app.currentTool==='cropTool'?'1':'0';
 try{
  var l=d.activeLayer,label=l.name,p=l.parent,b=stringIDToTypeID('artboardEnabled');
  while(p && p.typename==='LayerSet'){
   var r=new ActionReference();r.putProperty(stringIDToTypeID('property'),b);r.putIdentifier(stringIDToTypeID('layer'),p.id);
   var x=executeActionGet(r);if(x.hasKey(b)&&x.getBoolean(b)){label=p.name+' / '+label;break;}p=p.parent;
  }
  return s+'|'+encodeURIComponent(d.name)+'|'+encodeURIComponent(label);
 }catch(noLabel){return s;}
})()");
    }
    static string InspectIndicator(IntPtr expected,Func<bool> current,string query) {
        if(expected==IntPtr.Zero || GetForegroundWindow()!=expected || !current())return null;
        using(var gate=new PhotoshopScriptGate())using(var diagnostic=new PhotoshopDiagnostics(PhotoshopDiagnosticOperation.Indicator)) {
            object app=null;
            try {
                app=Marshal.GetActiveObject("Photoshop.Application");
                if(GetForegroundWindow()!=expected || !current()){diagnostic.Deferred();return null;}
                diagnostic.Stage(PhotoshopDiagnosticStage.ScriptBegin);
                var result=Convert.ToString(app.GetType().InvokeMember("DoJavaScript",BindingFlags.InvokeMethod,null,app,new object[]{query}));
                diagnostic.Stage(PhotoshopDiagnosticStage.ScriptComplete);diagnostic.Complete();return result;
            } catch {diagnostic.Failed();throw;}
            finally { if(app!=null && Marshal.IsComObject(app))Marshal.ReleaseComObject(app); }
        }
    }
    // A modal rejection must not allocate a screen shield on every retry.
    internal static void ProbeCropAccess(){Run("return app.documents.length;");}
    static object Run(string body) {return Execute(body,false);}
    public static int PropertiesPanelCommand(){
        return Convert.ToInt32(Run(@"var s=stringIDToTypeID,r=new ActionReference();r.putProperty(s('property'),s('menuBarInfo'));r.putEnumerated(s('application'),s('ordinal'),s('targetEnum'));var root=executeActionGet(r).getObjectValue(s('menuBarInfo'));
function find(d){var title=d.hasKey(s('title'))?d.getString(s('title')):'';if(title==='RECAST 属性' && d.hasKey(s('command')) && d.getInteger(s('command'))!==0)return d.getInteger(s('command'));if(d.hasKey(s('submenu'))){var l=d.getList(s('submenu'));for(var i=0;i<l.count;i++){var n=find(l.getObjectValue(i));if(n!==0)return n;}}return 0;}return find(root);"));
    }
    static object RunWithoutRedraw(string body) {return Execute(body,true);}
    const string SceneStringify = @"function j(v){if(v===null)return 'null';var t=typeof v;if(t==='string')return String.fromCharCode(34)+v.replace(/[\\\x22\u0000-\u001f]/g,function(c){return String.fromCharCode(92)+'u'+('0000'+c.charCodeAt(0).toString(16)).slice(-4);})+String.fromCharCode(34);if(t==='number'||t==='boolean')return String(v);var a=[],i;if(v instanceof Array){for(i=0;i<v.length;i++)a.push(j(v[i]));return '['+a.join(',')+']';}for(i in v)if(v.hasOwnProperty(i))a.push(j(i)+':'+j(v[i]));return '{'+a.join(',')+'}';}";
    // Follows this placement across disk awaits, never unrelated panel requests.
    internal static readonly System.Threading.AsyncLocal<Func<bool>> ReturnPermit=new System.Threading.AsyncLocal<Func<bool>>();
    internal static object RunLinkScript(string body,bool suppressRedraw,string expectedSession) {
        return Execute(body,suppressRedraw,new LinkPhotoshopConnection(expectedSession));
    }
    static object Execute(string body,bool suppressRedraw,LinkPhotoshopConnection link=null) {
        using(var diagnostic=new PhotoshopDiagnostics())using(var gate=new PhotoshopScriptGate()) {
        diagnostic.Stage(PhotoshopDiagnosticStage.GateAcquired);
        string stringify=SceneStringify;
        string script = "(function(){"+stringify+"try{return j({ok:true,value:(function(){"+body+"})()});}catch(e){return j({ok:false,error:String(e)});}})()";
        object app = null;
        IntPtr originalForeground=GetForegroundWindow();
        var originalInput=new LastInput {Size=(uint)Marshal.SizeOf(typeof(LastInput))};
        bool haveInput=GetLastInputInfo(ref originalInput);
        try {
            app = link==null?Marshal.GetActiveObject("Photoshop.Application"):link.Bind();
            diagnostic.Stage(PhotoshopDiagnosticStage.Connected);
            string output;
            using(var floating=PhotoshopWindow.ProtectFloatingDocument(originalForeground))
            {
            diagnostic.Stage(PhotoshopDiagnosticStage.FloatingReady);
            using(var repaint=suppressRedraw?PhotoshopRedrawScope.Begin():null) {
                diagnostic.Stage(PhotoshopDiagnosticStage.GuardReady);
                var permit=ReturnPermit.Value;
                if(permit!=null && !permit())throw new OperationCanceledException();
                if(link!=null)link.VerifyCurrent();
                diagnostic.Stage(PhotoshopDiagnosticStage.ScriptBegin);
                output=Convert.ToString(app.GetType().InvokeMember("DoJavaScript",BindingFlags.InvokeMethod,null,app,new object[] { script }));
                diagnostic.Stage(PhotoshopDiagnosticStage.ScriptComplete);
            }
            }
            // Dispose releases the lease. The shield can remain visible for
            // its settle timer; screen-guard.log owns actual shield teardown.
            diagnostic.Stage(PhotoshopDiagnosticStage.GuardLeaseReleased);
            var value=DecodeResponse(output);
            diagnostic.Stage(PhotoshopDiagnosticStage.Decoded);
            diagnostic.Complete();
            return value;
        } catch (COMException ex) {
            diagnostic.Failed();
            // Photoshop can temporarily leave the Running Object Table during a crop
            // preview. No script has run if GetActiveObject failed in this branch.
            if(IsRejectedCall(ex) || (app==null && unchecked((uint)ex.ErrorCode)==0x800401E3 && Process.GetProcessesByName("Photoshop").Length>0))throw new PhotoshopBusyException(ex);
            if(app!=null)throw new PhotoshopOutcomeUnknownException();
            throw new Exception("无法连接 Photoshop，请确认 PS 已打开。",ex);
        }
        catch (TargetInvocationException ex) {
            diagnostic.Failed();
            var rejected=ex.InnerException as COMException;
            if(rejected!=null && IsRejectedCall(rejected))throw new PhotoshopBusyException(rejected);
            throw new PhotoshopOutcomeUnknownException();
        }
        catch(Exception){diagnostic.Failed();throw;}
        finally {
            if(app != null && Marshal.IsComObject(app)) Marshal.ReleaseComObject(app);
            // Photoshop's COM server may activate its window during scripting. Restore
            // the caller's focus only if the user did not change focus/input meanwhile.
            var currentInput=new LastInput {Size=(uint)Marshal.SizeOf(typeof(LastInput))};
            IntPtr currentForeground=GetForegroundWindow();
            if(originalForeground!=IntPtr.Zero && currentForeground!=originalForeground && haveInput && GetLastInputInfo(ref currentInput) && currentInput.Time==originalInput.Time) {
                uint pid;GetWindowThreadProcessId(currentForeground,out pid);
                try { if(Process.GetProcessById((int)pid).ProcessName=="Photoshop")SetForegroundWindow(originalForeground); }catch(ArgumentException){}
            }
            diagnostic.Stage(PhotoshopDiagnosticStage.CleanupComplete);
        }
        }
    }
    public static Dictionary<string,object> Capture(string directory) {
        string file = Path.Combine(directory,"capture-"+Guid.NewGuid().ToString("N")+".png");
        string body = @"
if(!app.documents.length)throw new Error('请先在 Photoshop 打开图像，或改用纯文字创作。');
var source=app.activeDocument, oldUnits=app.preferences.rulerUnits, oldDialogs=app.displayDialogs, copy=null;
try {
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;
 var bounds=[0,0,source.width.as('px'),source.height.as('px')],region=false;
 try{var s=source.selection.bounds;bounds=[s[0].as('px'),s[1].as('px'),s[2].as('px'),s[3].as('px')];region=true;}catch(ignore){}
 var info={docId:source.id,docName:source.name,bounds:bounds,selection:region};
 copy=source.duplicate('AI Canvas Snapshot',true);
 if(region)copy.crop([UnitValue(bounds[0],'px'),UnitValue(bounds[1],'px'),UnitValue(bounds[2],'px'),UnitValue(bounds[3],'px')]);
 if(copy.mode!==DocumentMode.RGB)copy.changeMode(ChangeMode.RGB);
 copy.bitsPerChannel=BitsPerChannelType.EIGHT;
 try{copy.convertProfile('sRGB IEC61966-2.1',Intent.RELATIVECOLORIMETRIC,true,true);}catch(ignoreProfile){}
 info.width=copy.width.as('px');info.height=copy.height.as('px');
 var options=new PNGSaveOptions();options.compression=4;
 copy.saveAs(new File(PATH),options,true,Extension.LOWERCASE);
 return info;
} finally {
 if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);
 app.activeDocument=source;app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;
}".Replace("PATH",Quote(file));
        try {
            var meta = (Dictionary<string,object>)RunWithoutRedraw(body);
            return new Dictionary<string,object> { {"name",meta["docName"]}, {"dataUrl",ApiClient.DataUrl(File.ReadAllBytes(file))}, {"meta",meta} };
        } finally { if (File.Exists(file)) File.Delete(file); }
    }
    public static object Place(string dataUrl, IDictionary<string,object> meta, string directory) {
        if (!dataUrl.StartsWith("data:image/png;base64,")) throw new Exception("回传 PS 的图片需要为 PNG。");
        byte[] bytes = Convert.FromBase64String(dataUrl.Substring(dataUrl.IndexOf(',')+1));
        if (bytes.Length > 80*1024*1024) throw new Exception("回传图片超过 80 MB。");
        string file = Path.Combine(directory,"result-"+Guid.NewGuid().ToString("N")+".png");
        File.WriteAllBytes(file,bytes);
        string body = @"
var meta=META, file=new File(PATH), oldUnits=app.preferences.rulerUnits, oldDialogs=app.displayDialogs;
try {
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;
 var doc=null;
 if(meta && meta.docId){
  for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===meta.docId && app.documents[i].name===meta.docName){doc=app.documents[i];break;}
  if(!doc)throw new Error('原始文档已关闭或更名。结果已保留在画布；可下载后在 PS 中打开。');
 } else if(app.documents.length)doc=app.activeDocument;
 if(!doc){var opened=app.open(file);doc=opened.duplicate('AI Canvas result');opened.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument=doc;doc.activeLayer.name='AI Canvas · 生成结果';return {name:doc.name};}
 app.activeDocument=doc;
 var desc=new ActionDescriptor();desc.putPath(charIDToTypeID('null'),file);
 executeAction(charIDToTypeID('Plc '),desc,DialogModes.NO);
 var layer=doc.activeLayer;layer.name='AI Canvas · 生成结果';
 var b=meta&&meta.bounds?meta.bounds:[0,0,doc.width.as('px'),doc.height.as('px')];
 var r=layer.bounds,w=r[2].as('px')-r[0].as('px'),h=r[3].as('px')-r[1].as('px');
 if(w>0 && h>0){var scale=Math.min((b[2]-b[0])/w,(b[3]-b[1])/h)*100;layer.resize(scale,scale,AnchorPosition.MIDDLECENTER);}
 r=layer.bounds;layer.translate(UnitValue((b[0]+b[2]-r[0].as('px')-r[2].as('px'))/2,'px'),UnitValue((b[1]+b[3]-r[1].as('px')-r[3].as('px'))/2,'px'));
 return {name:doc.name};
} finally {app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;}
".Replace("META",Json.Encode(meta)).Replace("PATH",Quote(file));
        try { return RunWithoutRedraw(body); }
        finally { if (File.Exists(file)) File.Delete(file); }
    }
}
}
