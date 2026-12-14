using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using PSAICanvas;
class PublicVersionTests {
    static int count;
    static void Check(bool value,string text){if(!value)throw new Exception(text);count++;Console.WriteLine("PASS: "+text);}
    static void Set(object o,string name,object value){o.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).SetValue(o,value);}
    [STAThread]static void Main(string[] args){try{
        var expected=args[1];var latest=args[2];var currentPublic=BuildInfo.Display(expected);var nextPublic=BuildInfo.Display(latest);
        Check(BuildInfo.Version==expected && BuildInfo.DisplayVersion==currentPublic,"requested internal/public release identity matches compiled assembly");
        Check(BuildInfo.Display("0.3.192")=="0.3.2" && BuildInfo.Display("0.3.193")=="0.3.3","public sequence increments by one");
        Check(BuildInfo.Display("0.3.190")=="0.3.190","historical rollback keeps its original name");
        Check(BuildInfo.Display("")=="" && BuildInfo.Display("invalid")=="invalid","empty/unknown versions are not invented");
        Check(UpdatePackage.CompareVersions("0.3.191","0.3.190")>0,"internal updater order is strictly increasing");
        Check(UpdatePackage.CompareVersions("0.3.192","0.3.191")>0,"next update remains newer internally");
        Directory.CreateDirectory(args[0]);
        using(var updates=new UpdateService(args[0],Path.Combine(args[0],"profile"),BuildInfo.Version)){
            Set(updates,"latestVersion",latest);Set(updates,"status","发现新版本 "+latest);
            var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));
            Set(bar,"pluginUpdates",updates);Set(bar,"results",new List<FillResult>());
            var normalizers=typeof(FillBar).GetField("normalizers",BindingFlags.Instance|BindingFlags.NonPublic);
            normalizers.SetValue(bar,Activator.CreateInstance(normalizers.FieldType));
            var view=(Dictionary<string,object>)typeof(FillBar).GetMethod("PluginUpdateView",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,null);
            Check(Json.Str(view,"currentVersion")==currentPublic && Json.Str(view,"latestVersion")==nextPublic,"actual update UI view displays public names");
            Check(Json.Str(view,"status")=="发现新版本 "+nextPublic,"update status uses the same public name");
            var raw=Json.Object(Json.Encode(updates.View()));
            Check(Json.Str(raw,"currentVersion")==expected && Json.Str(raw,"latestVersion")==latest,"display conversion never mutates updater state");
        }
        Console.WriteLine("PASSED "+count+" FAILED 0");
    }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
}
