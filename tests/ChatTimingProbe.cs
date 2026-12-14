// Opt-in paid comparison. Use a fresh private profile for every model/version.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class ChatTimingProbe {
    static async Task Wait(WebView2 web,string predicate,int seconds) {
        var clock=Stopwatch.StartNew();
        while(clock.Elapsed.TotalSeconds<seconds){
            if(web.CoreWebView2!=null && await web.ExecuteScriptAsync("Boolean("+predicate+")")=="true")return;
            await Task.Delay(60);
        }
        throw new TimeoutException(predicate);
    }
    static async Task Measure(WebView2 web,string folder,string name,string prompt) {
        var sent=await web.ExecuteScriptAsync(@"(()=>{window.probe={paint:0};window.watcher=new MutationObserver(()=>{
          const turn=document.querySelectorAll('.assistant .text');
          if(turn.length>probe.before && turn[turn.length-1].textContent.trim() && !probe.scheduled){
            probe.scheduled=true;requestAnimationFrame(()=>requestAnimationFrame(()=>probe.paint=Date.now()));
          }});watcher.observe(document.body,{subtree:true,characterData:true,childList:true});
          probe.before=document.querySelectorAll('.assistant .text').length;
          let entry=document.querySelector('#input');entry.value="+Json.Encode(prompt)+@";
          entry.dispatchEvent(new Event('input'));const send=document.querySelector('#send');if(send.disabled||send.hidden)return false;probe.click=Date.now();send.click();return true;})()");
        if(sent!="true")throw new Exception("Composer did not send "+name);
        await Wait(web,"window.probe && probe.paint>0",240);
        await Wait(web,"!document.getElementById('send').disabled || document.querySelector('#stop')?.hidden",240);
        var clock=Stopwatch.StartNew();
        while(clock.Elapsed.TotalSeconds<220){
            var state=Json.Object(File.ReadAllText(Path.Combine(folder,"chat.json")));
            var message=Json.Array(state,"messages").OfType<System.Collections.Generic.Dictionary<string,object>>().LastOrDefault(m=>Json.Str(m,"role")=="user");
            var activity=message==null?null:CodexRpc.GetObject(message,"activity");
            if(activity!=null && Json.Str(message,"text")==prompt && Json.Str(activity,"state")=="completed"){
                var times=await web.ExecuteScriptAsync("watcher.disconnect();({clicked:probe.click,painted:probe.paint})");
                File.WriteAllText(Path.Combine(folder,name+".json"),Json.Encode(new{timing=Json.Object(times),activity=activity,model=Json.Str(state,"model"),effort=Json.Str(state,"effort")}));
                return;
            }
            await Task.Delay(150);
        }
        throw new TimeoutException("Turn did not complete");
    }
    [STAThread]static void Main(string[] args){
        var folder=Path.GetFullPath(args[0]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{executable=args[1],model="gpt-6.1-sol",effort="max",messages=new object[0]}));
        var chat=new CodexChatWindow(folder,delegate{});
        chat.Shown+=async delegate {
            try{
                var web=(WebView2)typeof(CodexChatWindow).GetField("web",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chat);
                await Wait(web,"document.querySelector('#model')?.value==='gpt-6.1-sol' && !document.querySelector('#model').disabled",90);
                await Measure(web,folder,"text","用两句话说明棚拍中如何给拉丝不锈钢布光，避免反光过曝。");
                string background=string.Join("\n",Enumerable.Range(1,24).Select(i=>"方案"+i+"：窗户在主体左边，右边使用黑旗，保持台面与墙面的色温一致。"));
                await Measure(web,folder,"long-setup","以下是这次拍摄的工作记录。只回复收到。\n"+background);
                await Measure(web,folder,"long","结合前面的工作记录，用两句话概括灯位与反光控制。");
                string image=Convert.ToBase64String(File.ReadAllBytes(args[2]));
                await web.ExecuteScriptAsync("(()=>{const b=Uint8Array.from(atob("+Json.Encode(image)+"),c=>c.charCodeAt(0)),d=new DataTransfer();d.items.add(new File([b],'scene.jpg',{type:'image/jpeg'}));const f=document.querySelector('#files');f.files=d.files;f.dispatchEvent(new Event('change'));})()");
                await Wait(web,"document.querySelectorAll('.attachment').length>0 && !document.getElementById('attach').disabled",30);
                await Measure(web,folder,"image","看这张照片，用两句话描述百叶窗在墙面和物体上留下的光影。");
            }catch(Exception e){Console.WriteLine(e.Message);Environment.ExitCode=1;}finally{chat.Shutdown();}
        };
        Application.Run(chat);
    }
}
