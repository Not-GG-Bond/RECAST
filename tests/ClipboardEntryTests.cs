using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Exercise the packaged chat and taskbar documents in their normal FillBar host.
class ClipboardEntryTests {
    const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();

    static async Task Click(WebView2 view,string selector){
        string js="(()=>{let b=document.querySelector("+Json.Encode(selector)+");if(!b||b.disabled||!b.onclick)return false;b.click();return true})()";
        var watch=Stopwatch.StartNew();
        while(watch.Elapsed.TotalSeconds<25){
            if(view.CoreWebView2!=null && await view.ExecuteScriptAsync(js)=="true")return;
            await Task.Delay(100);
        }
        throw new Exception("Button unavailable: "+selector);
    }
    static async Task Copy(WebView2 view,string selector,string label,string script,string folder){
        uint before=GetClipboardSequenceNumber();
        await Click(view,selector);
        for(int i=0;i<250 && before==GetClipboardSequenceNumber();i++)await Task.Delay(100);
        if(before==GetClipboardSequenceNumber())throw new Exception(label+" did not update the clipboard: "+await view.ExecuteScriptAsync("document.querySelector('#status')?.textContent"));
        var info=new ProcessStartInfo("python","-X utf8 \""+script+"\" 192 128 \""+Path.Combine(folder,label+".json")+"\""){UseShellExecute=false,CreateNoWindow=true};
        using(var reader=Process.Start(info)){
            await Task.Run(()=>reader.WaitForExit());
            if(reader.ExitCode!=0)throw new Exception(label+" readback failed.");
        }
        Console.WriteLine("PASS "+label+" actual button and clipboard readback");
    }
    [STAThread] static void Main(string[] args){
        string folder=Path.GetFullPath(args[0]), script=Path.GetFullPath(args[1]);
        Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",Path.Combine(folder,"profile"));
        Environment.SetEnvironmentVariable("PSAIFILL_PROPERTIES_PORT","0");
        Application.EnableVisualStyles();
        using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(wake)){
            bar.Shown+=async delegate{
                try{
                    var web=(WebView2)typeof(FillBar).GetField("web",Private).GetValue(bar);
                    var initialized=typeof(FillBar).GetField("initialized",Private);
                    for(int i=0;i<200 && !(bool)initialized.GetValue(bar);i++)await Task.Delay(100);
                    await Copy(web,"#canvas-copy","taskbar",script,folder);
                    var chat=(CodexChatWindow)typeof(FillBar).GetMethod("EnsureChat",Private).Invoke(bar,null);
                    chat.Open();
                    var chatView=(WebView2)typeof(CodexChatWindow).GetField("web",Private).GetValue(chat);
                    await Copy(chatView,"#copy-current","chat",script,folder);
                }catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
                finally{Application.ExitThread();}
            };
            Application.Run(bar);
        }
    }
}

