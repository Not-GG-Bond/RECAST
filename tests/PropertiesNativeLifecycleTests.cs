// Runs the installed UXP panel through Photoshop's native panel lifecycle.
// No image API, document access, document writes, or foreground UI automation.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using PSAICanvas;

class PropertiesNativeLifecycleTests {
    static MethodInfo run;
    static string panelId;
    static readonly List<object> events = new List<object>();
    static object Run(string code) {
        try { return run.Invoke(null, new object[] { code }); }
        catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
    }
    static string Common() {
        return @"
var target=PANEL;
function keyName(k){try{var n=typeIDToStringID(k);if(n)return n;}catch(ignore){}try{return typeIDToCharID(k);}catch(ignore2){return String(k);}}
function val(d,k,t){if(t===DescValueType.BOOLEANTYPE)return d.getBoolean(k);if(t===DescValueType.STRINGTYPE)return d.getString(k);if(t===DescValueType.INTEGERTYPE)return d.getInteger(k);if(t===DescValueType.DOUBLETYPE)return d.getDouble(k);if(t===DescValueType.UNITDOUBLE)return d.getUnitDoubleValue(k);if(t===DescValueType.ENUMERATEDTYPE)return keyName(d.getEnumerationValue(k));if(t===DescValueType.OBJECTTYPE)return desc(d.getObjectValue(k));if(t===DescValueType.LISTTYPE){var a=[],l=d.getList(k);for(var j=0;j<l.count;j++)a.push(val(l,j,l.getType(j)));return a;}return '[non-primitive]';}
function desc(d){var o={};for(var i=0;i<d.count;i++){var k=d.getKey(i);o[keyName(k)]=val(d,k,d.getType(k));}return o;}
function owl(command){var d=new ActionDescriptor(),r=new ActionReference();r.putEnumerated(stringIDToTypeID('application'),stringIDToTypeID('ordinal'),stringIDToTypeID('targetEnum'));d.putReference(charIDToTypeID('null'),r);d.putString(stringIDToTypeID('owlPanelID'),target);d.putString(stringIDToTypeID('owlCommand'),command);return desc(executeAction(stringIDToTypeID('owlAction'),d,DialogModes.NO));}
".Replace("PANEL", Json.Encode(panelId));
    }
    static Dictionary<string, object> State() {
        return (Dictionary<string, object>)Run(Common() + @"
var r=new ActionReference();r.putProperty(charIDToTypeID('Prpr'),stringIDToTypeID('panelList'));r.putEnumerated(stringIDToTypeID('application'),stringIDToTypeID('ordinal'),stringIDToTypeID('targetEnum'));var all=desc(executeActionGet(r)),list=all.panelList||[],found=null;
for(var i=0;i<list.length;i++)if(list[i].ID===target){found=list[i];break;}
var info=null,infoError='';try{info=owl('getPanelInfo');}catch(e){infoError=String(e);}
var palette=info&&info.panelInfo&&info.panelInfo.length?info.panelInfo[0]:null;
return {panelId:target,listed:found!==null,visible:found!==null&&found.visible===true,closed:palette?palette.closed===true:found===null,isIconic:palette?palette.isIconic===true:false,panel:found,info:info,infoError:infoError};
");
    }
    static void Command(string command) {
        Run(Common() + "return owl(" + Json.Encode(command) + ");");
    }
    static void Record(string action, object state) {
        var value = new Dictionary<string, object>{{"action",action},{"utc",DateTime.UtcNow.ToString("o")},{"state",state}};
        events.Add(value); Console.WriteLine(Json.Encode(value));
    }
    static void CheckProcess(int pid, long started) {
        var ps=Process.GetProcessById(pid);
        if(ps.HasExited || ps.StartTime.ToUniversalTime().Ticks!=started)throw new Exception("Photoshop session changed");
        ps.Refresh();if(!ps.Responding)throw new Exception("Photoshop is not responding");
    }
    [STAThread] static void Main(string[] args) {
        if(args.Length<6){Console.Error.WriteLine("Usage: <assembly> <pluginId> <panelId> <cycles> <dwellMs> <report>");Environment.ExitCode=2;return;}
        panelId="panelid.dynamic.uxp/"+args[1]+"/"+args[2];
        var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        run=assembly.GetType("PSAICanvas.Photoshop",true).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic);
        int cycles=int.Parse(args[3]),dwell=int.Parse(args[4]);
        var processes=Process.GetProcessesByName("Photoshop");
        if(processes.Length!=1)throw new Exception("Expected one existing Photoshop process");
        int pid=processes[0].Id;long started=processes[0].StartTime.ToUniversalTime().Ticks;
        bool initialKnown=false,initialVisible=false,initialClosed=true,initialIconic=false,passed=false;string error="",restoreError="";
        try {
            var initial=State();initialVisible=Json.Bool(initial,"visible");initialClosed=Json.Bool(initial,"closed");initialIconic=Json.Bool(initial,"isIconic");initialKnown=Json.Bool(initial,"listed")||Json.Str(initial,"infoError").Length==0;Record("initial",initial);
            if(!Json.Bool(initial,"listed"))throw new Exception("Target panel is not registered in the current Photoshop session; a newly installed panel may require a Photoshop restart.");
            for(int i=0;i<cycles;i++) {
                CheckProcess(pid,started);Command("show");Thread.Sleep(dwell);
                var shown=State();Record("show-"+(i+1),shown);
                if(Json.Bool(shown,"closed"))throw new Exception("Target native panel is still closed after show");
                CheckProcess(pid,started);Command("close");Thread.Sleep(Math.Min(200,dwell));
                var hidden=State();Record("close-"+(i+1),hidden);
                if(!Json.Bool(hidden,"closed"))throw new Exception("Target native panel is still open after close");
            }
            CheckProcess(pid,started);passed=true;
        }catch(Exception ex){error=ex.ToString();Environment.ExitCode=1;}
        finally {
            if(initialKnown)try{CheckProcess(pid,started);Command(initialClosed?"close":"show");Thread.Sleep(200);var restored=State();Record("restored",restored);if(Json.Bool(restored,"closed")!=initialClosed)throw new Exception("Target panel open/closed state was not restored");}catch(Exception ex){restoreError=ex.ToString();Environment.ExitCode=1;}
            var report=new{passed=passed&&restoreError.Length==0,pid=pid,panelId=panelId,cycles=cycles,dwellMs=dwell,initialVisible=initialVisible,initialClosed=initialClosed,initialIconic=initialIconic,error=error,restoreError=restoreError,events=events,limit="An iconic/drawer panel may be open but not pixel-visible while Photoshop is in the background; lifecycle success alone is not full visible native painting verification."};
            File.WriteAllText(args[5],Json.Encode(report));Console.WriteLine("REPORT "+args[5]);
        }
    }
}
