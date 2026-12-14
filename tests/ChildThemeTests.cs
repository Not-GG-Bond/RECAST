using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using PSAICanvas;

class ChildThemeTests {
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr window,int index);
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    [STAThread]static int Main(string[] args){
        try{
            string folder=Path.Combine(Path.GetFullPath(args[0]),"child-theme-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
            Check(InterfacePreferences.Get(folder)=="ios" && InterfacePreferences.GetTheme(folder)=="dark","New plugin profile shares a dark default across child windows");
            string file=Path.Combine(folder,"interface.json");File.WriteAllText(file,"{\"appearance\":\"classic\",\"theme\":\"dark\",\"futureOption\":\"keep\"}");
            InterfacePreferences.SetTheme(folder,"light");Check(InterfacePreferences.Get(folder)=="classic" && Json.Str(Json.Object(File.ReadAllText(file)),"futureOption")=="keep","Theme write preserves style and unrelated settings");
            InterfacePreferences.Set(folder,"ios");Check(InterfacePreferences.GetTheme(folder)=="light","Style write preserves the shared light preference");
            bool rejected=false;try{InterfacePreferences.SetTheme(folder,"unknown");}catch{rejected=true;}Check(rejected && InterfacePreferences.GetTheme(folder)=="light","Invalid theme is rejected without changing the saved choice");
            Parallel.Invoke(()=>{for(int i=0;i<20;i++)InterfacePreferences.SetTheme(folder,"dark");},()=>{for(int i=0;i<20;i++)InterfacePreferences.Set(folder,"classic");});
            Check(InterfacePreferences.GetTheme(folder)=="dark" && InterfacePreferences.Get(folder)=="classic" && Json.Str(Json.Object(File.ReadAllText(file)),"futureOption")=="keep","Concurrent child and taskbar preference writes retain both settings");
            using(var owner=new Form())using(var chat=new CodexChatWindow(folder,text=>{})){
                owner.ShowInTaskbar=false;owner.StartPosition=FormStartPosition.Manual;owner.Location=new Point(-32000,-32000);
                typeof(CodexChatWindow).GetField("photoshopOwner",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(chat,owner.Handle);
                IntPtr handle=chat.Handle;Application.DoEvents();
                Check(!chat.Visible && !owner.Visible,"Native ownership checks create no visible window");
                Check(!chat.ShowInTaskbar && !chat.ShowIcon && (GetWindowLongPtr(handle,-20).ToInt64()&0x40000)==0,"Conversation child has no separate application taskbar icon");
                Check(GetWindow(handle,4)==owner.Handle,"Conversation native owner is the Photoshop host window");
                chat.UpdateTheme("light");Check(chat.BackColor==Color.White,"Native child background follows shared light theme");
                chat.UpdateTheme("dark");Check(chat.BackColor==Color.FromArgb(30,30,30),"Native child background follows shared neutral gray dark theme");
                InterfacePreferences.SetTheme(folder,"light");chat.UpdateTheme(InterfacePreferences.GetTheme(folder));
                Check(chat.BackColor==Color.White && InterfacePreferences.Get(folder)=="classic","Child restores the latest saved theme without changing style");
            }
            return 0;
        }catch(Exception ex){Console.WriteLine("FAIL: "+ex);return 1;}
    }
}
