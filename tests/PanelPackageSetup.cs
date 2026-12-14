using System;
using System.IO;
using PSAICanvas;
class PanelPackageSetup {
    static int Main(string[] args){try{
        string installer=PanelInstaller.FindInstaller();if(!File.Exists(installer))throw new Exception("Adobe installation service missing");
        Console.WriteLine(PanelInstaller.Ensure(Path.GetFullPath(args[0]),Path.GetTempPath()).GetAwaiter().GetResult());
        string info=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),"Adobe","UXP","PluginsInfo","v1","PS.json");
        if(!PanelInstaller.Registered(info,PanelInstaller.PanelVersion))throw new Exception("Package was not registered");
        Console.WriteLine("PASS: packaged host logic registers the CCX through Adobe without Developer Tools");return 0;
    }catch(Exception ex){Console.WriteLine("FAIL: "+ex.Message);return 1;}}
}
