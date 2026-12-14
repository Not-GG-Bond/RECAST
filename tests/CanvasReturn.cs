// Private WebView2 test profile only. No Photoshop reads, hooks, OS input or foreground activation.
using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PSAICanvas;
using Microsoft.Web.WebView2.WinForms;
class CanvasReturn {
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Get(object target,string name){return target.GetType().GetField(name,Flags).GetValue(target);}
    static void Set(object target,string name,object value){target.GetType().GetField(name,Flags).SetValue(target,value);}
    static void Call(object target,string name,params object[] args){target.GetType().GetMethod(name,Flags).Invoke(target,args);}
    static async Task Run(){
        using(var gate=new PhotoshopScriptGate())using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            bar.Location=new Point(-28500,-28500);var rest=(System.Windows.Forms.Timer)Get(bar,"restTimer");rest.Stop();bar.Show();
            var wait=Stopwatch.StartNew();while(!(bool)Get(bar,"initialized") && wait.ElapsedMilliseconds<16000)await Task.Delay(30);
            if(!(bool)Get(bar,"initialized"))throw new Exception("isolated view init");
            ((System.Windows.Forms.Timer)Get(bar,"timer")).Stop();rest.Stop();bar.Show();await Task.Delay(400);
            var web=(WebView2)Get(bar,"web");var full=bar.Size;
            var type=typeof(FillBar).GetNestedType("LayerStudioPage",BindingFlags.NonPublic);
            var page=(UserControl)Activator.CreateInstance(type,new object[]{bar});page.Visible=false;page.Dock=DockStyle.Fill;
            bar.Controls.Add(page);Set(bar,"layerStudio",page);
            foreach(string action in new[]{"back","escape","success"}){
                web.Hide();Set(bar,"studioOpen",true);Call(page,"StartDirect");Set(page,"viewport",new Rectangle(-28500,-28500,1000,770));
                bar.MinimumSize=Size.Empty;bar.Size=new Size(1000,770);page.Show();page.BringToFront();Call(page,"Sync");
                Set(bar,"pendingResting",true);Set(bar,"restTransitionSerial",43);
                if(action=="back")((Button)Get(page,"back")).PerformClick();
                else if(action=="escape")Call(page,"ProcessCmdKey",new Message(),Keys.Escape);
                else Call(page,"FinishImport","已回填");
                Call(bar,"CompleteTaskbarRest",43);await Task.Delay(200);
                if(!web.Visible || page.Visible || (bool)Get(bar,"studioOpen") || bar.Size!=full || (bool)Get(bar,"taskbarResting") || ((System.Windows.Forms.Timer)Get(page,"frameClock")).Enabled)throw new Exception("return "+action+" "+bar.Size+" expected "+full);
                if(await web.CoreWebView2.ExecuteScriptAsync("!document.body.classList.contains('taskbar-resting') && !!document.getElementById('layer-studio-open')")!="true")throw new Exception("web content");
                Console.WriteLine("PASS "+action+" restored WebView and size, ignored stale rest callback");
            }
            rest.Start();await Task.Delay(1050);rest.Stop();
            if(!(bool)Get(bar,"taskbarResting"))throw new Exception("auto-collapse");
            Console.WriteLine("PASS idle capsule after return");
        }
    }
    [STAThread]static void Main(){
        Environment.SetEnvironmentVariable("RECAST_DATA_DIR",Path.Combine(Path.GetTempPath(),"recast-canvas-fixture-"+Guid.NewGuid().ToString("N")));
        Environment.SetEnvironmentVariable("RECAST_STARTUP_MODE","webview");Environment.SetEnvironmentVariable("RECAST_PROPERTIES_PORT","0");
        Application.EnableVisualStyles();using(var context=new ApplicationContext()){
            EventHandler start=null;start=async delegate{Application.Idle-=start;try{await Run();}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}finally{context.ExitThread();}};
            Application.Idle+=start;Application.Run(context);
        }
    }
}


