using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using PSAICanvas;

// Real Photoshop/host regression. Owns only named test documents and an
// isolated profile; --paced permits foreground inspection between arrivals.
class ScreenSwitchIntegrationTests {
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,System.Text.StringBuilder caption,int size);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,System.Text.StringBuilder caption,int size);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern IntPtr GetTopWindow(IntPtr parent);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
    static readonly Type Scope=typeof(Photoshop).Assembly.GetType("PSAICanvas.PhotoshopRedrawScope");
    static readonly object ShieldGate=Scope.GetField("gate",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
    static int stop,samples,unprotected,critical;static string monitorFolder;static IntPtr monitorRoot;static uint monitorPid;
    static object Ps(string code){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    static object Host(FillBar host,string name,params object[] args){return typeof(FillBar).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(host,args);}
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    static object ReadState(string readOnlyScript){
        var clock=Stopwatch.StartNew();
        for(;;){
            try{return Ps(readOnlyScript);}
            catch(PhotoshopBusyException){if(clock.ElapsedMilliseconds>=2000)throw;Thread.Sleep(60);}
        }
    }
    static string State(){return Json.Encode(ReadState("var d=app.activeDocument,s=[];try{var b=d.selection.bounds;for(var i=0;i<4;i++)s.push(b[i].as('px'));}catch(empty){}return {doc:d.id,layer:d.activeLayer.id,history:d.historyStates.length,layers:d.layers.length,selection:s};"));}
    static void Mark(string folder,string phase){File.AppendAllText(Path.Combine(folder,"events.csv"),DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+","+phase+Environment.NewLine);}
    static void FocusDockedFixture(){
        Ps("app.bringToFront();return true;");
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<4000){
            if(GetForegroundWindow()==monitorRoot)return;
            SetForegroundWindow(monitorRoot);
            Thread.Sleep(50);
        }
        throw new Exception("Setup failed: the docked Photoshop test canvas did not receive foreground before the return.");
    }
    static void FloatCurrentFixture(string caption){
        // Resolve Photoshop's own Float in Window command at run time. Only
        // detach the active disposable fixture, leaving user document tabs alone.
        int command=Convert.ToInt32(Ps(@"var s=stringIDToTypeID,r=new ActionReference();
            r.putProperty(s('property'),s('menuBarInfo'));r.putEnumerated(s('application'),s('ordinal'),s('targetEnum'));
            function find(d){var t=d.hasKey(s('title'))?d.getString(s('title')):'';
             if((t==='在窗口中浮动'||t.replace(/&/g,'').toLowerCase()==='float in window') && d.hasKey(s('command')))return d.getInteger(s('command'));
             if(d.hasKey(s('submenu'))){var a=d.getList(s('submenu'));for(var i=0;i<a.count;i++){var n=find(a.getObjectValue(i));if(n)return n;}}return 0;}
            return find(executeActionGet(r).getObjectValue(s('menuBarInfo')));"));
        Check(command!=0 && PostMessage(monitorRoot,0x111,new IntPtr(unchecked((ushort)command)),IntPtr.Zero),"Float only the active disposable document");
        var clock=Stopwatch.StartNew();var seen=new HashSet<string>();
        while(clock.ElapsedMilliseconds<5000){
            for(var candidate=GetTopWindow(IntPtr.Zero);candidate!=IntPtr.Zero;candidate=GetWindow(candidate,2)){
                uint pid;
                if(candidate==monitorRoot || !IsWindowVisible(candidate) || GetWindowThreadProcessId(candidate,out pid)==0 || pid!=monitorPid)continue;
                var title=new System.Text.StringBuilder(512);GetWindowText(candidate,title,title.Capacity);
                if(!title.ToString().Contains(caption))continue;
                if(seen.Add(candidate.ToString())){
                    var type=new System.Text.StringBuilder(128);GetClassName(candidate,type,type.Capacity);
                    Console.WriteLine("Detached document HWND="+candidate+", main="+monitorRoot+", class="+type);
                }
                if(GetForegroundWindow()==candidate)return;
                SetForegroundWindow(candidate);
            }
            Thread.Sleep(50);
        }
        throw new Exception("Detached fixture did not receive foreground");
    }
    static void PaintTestCanvas(string hex){Ps(@"var d=app.activeDocument,c=new SolidColor(),w=d.width.as('px'),h=d.height.as('px');
function rect(x,y,r,b,color){c.rgb.hexValue=color;d.selection.select([[x*w,y*h],[r*w,y*h],[r*w,b*h],[x*w,b*h]]);d.selection.fill(c);}
c.rgb.hexValue='"+hex+@"';d.selection.selectAll();d.selection.fill(c);
rect(.03,.04,.97,.07,'B8D44A');rect(.03,.93,.97,.96,'B8D44A');rect(.04,.07,.07,.93,'B8D44A');rect(.93,.07,.96,.93,'B8D44A');
rect(.32,.35,.68,.65,'37764E');d.selection.deselect();return true;");}
    static void Wait(string folder,string name,bool paced){if(!paced)return;File.WriteAllText(Path.Combine(folder,"waiting"),name);Console.WriteLine("WAITING: "+name);var until=Stopwatch.StartNew();while(!File.Exists(Path.Combine(folder,name))){if(until.ElapsedMilliseconds>240000)throw new TimeoutException(name);Thread.Sleep(100);}}
    static void MonitorFrames(){
        while(Thread.VolatileRead(ref stop)==0){
            lock(ShieldGate){
                bool foreground=(bool)Scope.GetMethod("PhotoshopForeground",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{GetForegroundWindow(),monitorRoot,monitorPid});
                if(Thread.VolatileRead(ref critical)!=0 && PhotoshopScriptGate.Executing && foreground){
                    var shields=(IDictionary)Scope.GetField("shields",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
                    object guard=shields.Contains(monitorRoot)?shields[monitorRoot]:null;
                    IntPtr root=monitorRoot,frame=guard==null?IntPtr.Zero:(IntPtr)guard.GetType().GetProperty("Window",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(guard,null);
                    bool above=false;for(var w=GetWindow(root,3);w!=IntPtr.Zero;w=GetWindow(w,3))if(w==frame){above=true;break;}
                    int style=frame==IntPtr.Zero?0:GetWindowLong(frame,-20);
                    // Missing/hidden protection during the critical phase is a
                    // failure too; the previous monitor silently skipped it.
                    Interlocked.Increment(ref samples);if(frame==IntPtr.Zero || !IsWindowVisible(frame) || !above || (style&8)==0){Interlocked.Increment(ref unprotected);File.AppendAllText(Path.Combine(monitorFolder,"z-order.txt"),DateTime.UtcNow.ToString("o")+" root="+root+" frame="+frame+" foreground="+GetForegroundWindow()+" above="+above+" style="+style.ToString("x")+Environment.NewLine);}
                }
            }
            Thread.Sleep(5);
        }
    }
    static void Fixture(string file,int n){using(var image=new Bitmap(800,520,PixelFormat.Format32bppArgb)){using(var g=Graphics.FromImage(image)){g.Clear(Color.Transparent);using(var b=new SolidBrush(new[]{Color.OrangeRed,Color.DodgerBlue,Color.Gold,Color.MediumPurple}[n]))g.FillRectangle(b,12,12,776,496);g.FillEllipse(Brushes.White,300,160,200,200);}using(var stream=new MemoryStream()){image.Save(stream,ImageFormat.Png);File.WriteAllBytes(file,PngColorProfile.AsSrgb(stream.ToArray()));}}}
    [STAThread]static void Main(string[] args){
        string folder=Path.GetFullPath(args[0]);bool paced=args.Contains("--paced"),observe=args.Contains("--observe"),target=args.Contains("--target");int count=args.Contains("--single")?1:4;Directory.CreateDirectory(folder);
        monitorFolder=folder;
        monitorRoot=(IntPtr)typeof(Photoshop).Assembly.GetType("PSAICanvas.PhotoshopWindow").GetMethod("Find",BindingFlags.Static|BindingFlags.NonPublic,null,Type.EmptyTypes,null).Invoke(null,null);
        if(monitorRoot==IntPtr.Zero || GetWindowThreadProcessId(monitorRoot,out monitorPid)==0)throw new Exception("Could not identify the Photoshop fixture window.");
        string old=Environment.GetEnvironmentVariable("PSAICANVAS_DATA_DIR");Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",Path.Combine(folder,"profile"));
        Dictionary<string,object> session=null;Thread monitor=null;
        try{
            session=(Dictionary<string,object>)Ps("var previous=app.documents.length?app.activeDocument.id:0,d=app.documents.add(UnitValue(1200,'px'),UnitValue(800,'px'),72,'AI Fill return target TEST',NewDocumentMode.RGB,DocumentFill.WHITE,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1');d.selection.select([[200,140],[1000,140],[1000,660],[200,660]]);return {previous:previous,target:d.id};");
            if(observe){PaintTestCanvas("178A87");Ps("app.activeDocument.selection.select([[200,140],[1000,140],[1000,660],[200,660]]);return true;");}
            var captured=FillCapture.CaptureForGeneration(folder,"auto","");var source=(Dictionary<string,object>)captured["meta"];
            session["working"]=Ps("var b=app.documents.add(UnitValue(1000,'px'),UnitValue(700,'px'),72,'AI Fill working screen TEST',NewDocumentMode.RGB,DocumentFill.WHITE,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1');b.artLayers.add().name='Keep working';b.selection.select([[80,90],[430,90],[430,420],[80,420]]);return b.id;");
            if(observe){PaintTestCanvas("8647BD");if(target)Ps("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+session["target"]+")app.activeDocument=app.documents[i];return true;");}
            if(args.Contains("--floating"))FloatCurrentFixture(target?"AI Fill return target TEST":"AI Fill working screen TEST");
            else FocusDockedFixture();
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var host=new FillBar(signal)){
                Host(host,"LoadData");var results=(List<FillResult>)typeof(FillBar).GetField("results",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(host);
                string output=Path.Combine(folder,"profile","outputs");Directory.CreateDirectory(output);
                for(int n=0;n<count;n++){
                    string name="variant-"+(n+1)+".png",path=Path.Combine(output,name);Fixture(path,n);
                    var meta=new Dictionary<string,object>(source);meta["bounds"]=new[]{200,140,1000,660};meta["batchId"]="screen-switch";meta["variant"]=n+1;meta["variantCount"]=4;meta["colorPreset"]=ColorPreset.Id;
                    meta["variantCount"]=count;
                    if(observe)meta["colorPresetApplied"]=true;
                    if(count>1)BatchLayer.SetCanvas(meta,path,n==0?null:results[0].Meta);results.Add(new FillResult{Id="screen-"+n,File=name,Meta=meta,Pending=true,Created=DateTime.Now.ToString("s")});
                }
                Host(host,"GalleryView",new object[]{null});
                File.WriteAllText(Path.Combine(folder,"ready.json"),Json.Encode(session));
                Wait(folder,"go",paced||observe);if(File.Exists(Path.Combine(folder,"abort")))throw new Exception("Visible test canvas could not be calibrated.");
                monitor=new Thread(MonitorFrames){IsBackground=true};monitor.Start();
                Mark(folder,"begin");
                for(int n=0;n<count;n++){
                    if(observe && n>0)Thread.Sleep(1800);
                    string working=State();int before=samples;
                    Mark(folder,"start-"+(n+1));Interlocked.Exchange(ref critical,1);try{Host(host,"TryPlace",false,true);}finally{Interlocked.Exchange(ref critical,0);}Mark(folder,"placed-"+(n+1));
                    Check(!results[n].Pending && Json.Bool(results[n].Meta,"colorPresetApplied"),"preset and automatic batch return completed for arrival "+(n+1)+"; "+typeof(FillBar).GetField("phase",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(host));
                    if(target)Check(Convert.ToInt32(ReadState("return app.activeDocument.id;"))==Convert.ToInt32(session["target"]),"target remains active");else Check(State()==working,"arrival "+(n+1)+" preserves the active working document, layer, selection and history");
                    if(!observe || samples>before)Check(samples>before,"real Photoshop operations used the foreground frame guard for arrival "+(n+1));
                    else Console.WriteLine("No foreground-only z-order samples for arrival "+(n+1)+"; independent desktop observation remains active.");
                    Wait(folder,"next-"+(n+1),paced);
                }
                if(observe){Thread.Sleep(1400);Mark(folder,"stable");}
                Check(unprotected==0,"foreground guard remained above Photoshop across "+samples+" native z-order samples; uncovered="+unprotected);
                Check(results.Select(r=>Convert.ToInt32(r.Meta["layerId"])).Distinct().Count()==1,"four streamed results use one outer layer");
                Check(Directory.GetFiles(output,"*.psd").Length==(count>1?1:0) && Directory.GetFiles(output,"*.psb").Length==0,"PSD container count matches batch size");
                Check(Directory.GetFiles(output,"*.pending.psd").Length==0,"atomic commit leaves no unfinished PSD");
                string beforeClipboard=State();var clipboard=FillCapture.CaptureClipboard(folder);Check(clipboard.Png.Length>0 && State()==beforeClipboard,"copy-current-image export preserves the working document and its selection");
                string beforeFailure=State();try{Ps("var previous=app.activeDocument,copy=null;try{copy=app.documents.add(UnitValue(64,'px'),UnitValue(64,'px'),72,'AI Fill failure TEST');throw new Error('intentional regression failure');}finally{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument=previous;}");throw new Exception("Expected failure");}catch(Exception e){Check(e.ToString().Contains("intentional regression failure"),"script failure is surfaced without replaying the operation");}
                Check(State()==beforeFailure,"failure cleanup restores the working document");
                File.WriteAllText(Path.Combine(folder,"done"),"passed");Wait(folder,"finish",paced);
            }
        }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
        finally{
            Interlocked.Exchange(ref stop,1);if(monitor!=null)monitor.Join(2000);
            if(session!=null)try{Ps("var s="+Json.Encode(session)+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.target || app.documents[i].id===s.working)app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.previous)app.activeDocument=app.documents[i];return true;");}catch(Exception e){Console.WriteLine("CLEANUP: "+e.Message);Environment.ExitCode=1;}
            Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",old);
        }
    }
}
