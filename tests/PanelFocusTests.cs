using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Every window and native focus change in this executable belongs to a private,
// unswitched desktop. There are deliberately no SendInput or mouse injection APIs.
class PanelFocusTests : Form {
    [StructLayout(LayoutKind.Sequential)]struct Rect {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct Gui {public int Size,Flags;public IntPtr Active,Focus,Capture,Menu,Move,Caret;public Rect CaretRect;}
    [DllImport("user32.dll")]static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool GetUserObjectInformation(IntPtr handle,int index,StringBuilder value,int count,out int needed);
    [DllImport("user32.dll")]static extern IntPtr SetFocus(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref Gui info);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32.dll")]static extern bool EnableWindow(IntPtr window,bool enable);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll")]static extern bool SetKeyboardState(byte[] keys);
    [DllImport("user32.dll")]static extern short GetKeyState(int key);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateWindowEx(int exStyle,string className,string title,int style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr data);
    [DllImport("user32.dll")]static extern bool DestroyWindow(IntPtr window);
    const uint ActivateHost=0x8011,FocusCanvas=0x8012;
    static string desktop;
    readonly string root,output;
    readonly WebView2 web=new WebView2 {Dock=DockStyle.Fill};
    readonly TextBox nativeEditor=new TextBox {Text="prompt native editor",Dock=DockStyle.Top};
    Process fixture;
    IntPtr ps,canvas,psEditor,psDialog,logicalForeground;
    PhotoshopFocusGuard guard;
    bool finished;
    protected override bool ShowWithoutActivation {get{return true;}}
    static void Check(bool value,string name){Console.WriteLine((value?"PASS: ":"FAIL: ")+name);if(!value)throw new Exception(name);}
    static void PrivateDesktop(){int needed;var name=new StringBuilder(200);if(!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,400,out needed) || name.ToString()!=desktop || !desktop.StartsWith("AI-Fill-Focus-Test-",StringComparison.Ordinal))throw new Exception("Refusing focus operations outside the designated private desktop");}
    static IntPtr NativeFocus(){var gui=new Gui {Size=Marshal.SizeOf(typeof(Gui))};if(!GetGUIThreadInfo(GetCurrentThreadId(),ref gui))throw new Exception("GetGUIThreadInfo failed");return gui.Focus;}
    static async Task Wait(Func<bool> ready,string name,int milliseconds=5000){var clock=Stopwatch.StartNew();while(clock.ElapsedMilliseconds<milliseconds){if(ready())return;await Task.Delay(20);}throw new Exception("Timed out: "+name);}
    [STAThread]static void Main(string[] args){
        desktop=args[args.Length-1];
        try{
            PrivateDesktop();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            if(args[0]=="--fixture"){Application.Run(new Fixture(args[1]));return;}
            using(var writer=new StreamWriter(args[2],false,new UTF8Encoding(false)) {AutoFlush=true}){Console.SetOut(writer);Application.Run(new PanelFocusTests(args[1],Path.GetDirectoryName(args[2])));}
        }catch(Exception ex){try{string errorPath=args.Length>2?(args[0]=="--fixture"?args[1]+".error":args[2]):Path.Combine(Path.GetTempPath(),"focus-test-failure.log");File.AppendAllText(errorPath,"FAIL: "+ex+Environment.NewLine);}catch{}Environment.ExitCode=1;}
    }
    PanelFocusTests(string root,string output){this.root=root;this.output=output;Text="Isolated AI Fill focus";StartPosition=FormStartPosition.Manual;Location=new Point(50,80);ClientSize=new Size(760,250);ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;Controls.Add(web);Controls.Add(nativeEditor);Load+=async delegate{try{await Run();Finish(null);}catch(Exception ex){Finish(ex);}};}
    void Finish(Exception error){if(finished)return;finished=true;if(error!=null){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}if(guard!=null)guard.Dispose();web.Dispose();if(fixture!=null && !fixture.HasExited){PostMessage(ps,0x10,IntPtr.Zero,IntPtr.Zero);if(!fixture.WaitForExit(1500))fixture.Kill();}Close();}
    Task HostFocus(){PrivateDesktop();logicalForeground=ps;return Task.FromResult(true);}
    async Task EditorFocus(IntPtr editor){await HostFocus();SetFocus(editor);await Wait(()=>NativeFocus()==editor || (editor==web.Handle && IsChild(web.Handle,NativeFocus())),"panel editor focus");}
    async Task Run(){
        Check(true,"test thread is confined to a private desktop");
        await ContextModalTests.Run();
        string metadata=Path.Combine(output,"fixture-"+Guid.NewGuid().ToString("N")+".txt");
        var start=new ProcessStartInfo(Application.ExecutablePath,"--fixture \""+metadata+"\" "+desktop) {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=output};
        fixture=Process.Start(start);await Wait(()=>File.Exists(metadata),"private native host process");
        string[] handles=File.ReadAllText(metadata).Split(',');ps=new IntPtr(long.Parse(handles[0]));canvas=new IntPtr(long.Parse(handles[1]));psEditor=new IntPtr(long.Parse(handles[2]));psDialog=new IntPtr(long.Parse(handles[3]));
        uint pid;GetWindowThreadProcessId(ps,out pid);Check(pid!=(uint)Process.GetCurrentProcess().Id,"host and embedded taskbar run in separate processes");
        Check(PhotoshopPanelHost.Attach(Handle,ps),"actual cross-process native SetParent attaches the taskbar");
        // Windows does not grant foreground activation to an unswitched desktop.
        // Inject that one lookup; handles, queues, focus changes and WebView remain real.
        guard=new PhotoshopFocusGuard(this,()=>ps,()=>logicalForeground);
        var focusEvents=new System.Collections.Generic.List<bool>();guard.FocusChanged+=value=>focusEvents.Add(value);
        await EditorFocus(nativeEditor.Handle);nativeEditor.SelectAll();Check(nativeEditor.SelectionLength==nativeEditor.TextLength,"editor retains local select-all before returning to canvas");
        Check(!guard.ReleaseTo(psEditor) && NativeFocus()==nativeEditor.Handle,"No forced transfer into a Photoshop numeric field");
        guard.RefreshFocus();Check(guard.IsFocused && focusEvents.Count==1 && focusEvents[0],"native editor focus reports an active taskbar");
        guard.RefreshFocus();Check(focusEvents.Count==1,"unchanged focus does not emit duplicate appearance events");
        Check(guard.ReleaseTo(canvas),"canvas click returns keyboard focus from the native editor");Check(NativeFocus()==canvas,"focus lands on the exact Photoshop canvas HWND");
        guard.RefreshFocus();Check(!guard.IsFocused && focusEvents.Count==2 && !focusEvents[1],"canvas focus reports an inactive taskbar");
        Check(!guard.ReleaseTo(psEditor) && NativeFocus()==canvas,"existing Photoshop focus is preserved rather than redirected");
        await EditorFocus(nativeEditor.Handle);Check(!guard.ReleaseTo(nativeEditor.Handle) && NativeFocus()==nativeEditor.Handle,"clicks inside the taskbar retain editor focus");
        using(var chat=new Form {ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(900,100)}){
            var chatInput=new TextBox {Dock=DockStyle.Fill};chat.Controls.Add(chatInput);chat.Show();await EditorFocus(nativeEditor.Handle);
            Check(!guard.ReleaseTo(chatInput.Handle) && NativeFocus()==nativeEditor.Handle,"standalone chat and foreign windows are excluded");
            logicalForeground=chat.Handle;Check(!guard.ReleaseTo(canvas),"another foreground window blocks delayed canvas handoff");
            guard.RefreshFocus();Check(!guard.IsFocused,"separate chat foreground reports the taskbar inactive");
        }
        await EditorFocus(nativeEditor.Handle);EnableWindow(ps,false);Check(!guard.ReleaseTo(canvas),"disabled Photoshop host blocks modal-dialog handoff");EnableWindow(ps,true);
        uint dialogPid;GetWindowThreadProcessId(psDialog,out dialogPid);Check(psDialog!=IntPtr.Zero && dialogPid==pid,"modal-style fixture belongs to the Photoshop host process");
        await EditorFocus(nativeEditor.Handle);Check(!guard.ReleaseTo(psDialog) && NativeFocus()==nativeEditor.Handle,"modal dialog targets do not steal taskbar focus");
        await EditorFocus(nativeEditor.Handle);Check(guard.HandleClick(canvas),"valid observed canvas click queues focus release");guard.HandleClick(nativeEditor.Handle);await Task.Delay(100);Check(NativeFocus()==nativeEditor.Handle,"later taskbar click invalidates an earlier queued canvas release");
        Check(guard.HandleClick(canvas),"canvas click is queued after editing");await Wait(()=>NativeFocus()==canvas,"queued focus release");await Task.Delay(1100);Check(NativeFocus()==canvas,"taskbar does not reacquire focus after returning to canvas");
        await EditorFocus(psEditor);
        Check(PhotoshopEditingState.PanelField(psEditor) && !PhotoshopEditingState.PanelField(canvas),"Recognize actual native field and canvas handles");
        SendMessage(psEditor,0xB1,new IntPtr(2),new IntPtr(5));
        for(int tick=0;tick<30;tick++){
            guard.RefreshFocus();guard.HandleClick(psEditor);await Task.Delay(100);
            if(NativeFocus()!=psEditor)throw new Exception("Native field lost focus while paused");
        }
        Check(SendMessage(psEditor,0xB0,IntPtr.Zero,IntPtr.Zero).ToInt32()==(2|(5<<16)),"Native selection survives three seconds of queued events");
        SendMessage(psEditor,0xB1,IntPtr.Zero,new IntPtr(-1));
        SendMessage(psEditor,0x102,new IntPtr('1'),IntPtr.Zero);
        await Task.Delay(850);guard.HandleClick(psEditor);await Task.Delay(400);
        SendMessage(psEditor,0x102,new IntPtr('2'),IntPtr.Zero);
        Check(NativeFocus()==psEditor && SendMessage(psEditor,0xE,IntPtr.Zero,IntPtr.Zero).ToInt32()==2 &&
            SendMessage(psEditor,0xB0,IntPtr.Zero,IntPtr.Zero).ToInt32()==(2|(2<<16)),"Second digit appends after idle without reselecting the first digit");
        await WebViewChecks();
        await EditorFocus(nativeEditor.Handle);Check(guard.HandleClick(canvas),"pending release can be queued before disposal");guard.Dispose();await Task.Delay(100);Check(NativeFocus()==nativeEditor.Handle && !guard.ReleaseTo(canvas),"disposing guard cancels queued releases and further focus changes");
        using(var lifecycle=new PhotoshopFocusGuard(this,()=>ps,()=>logicalForeground)){
            Check(lifecycle.Start(),"mouse observer starts on the private desktop without injecting input");
            Check(lifecycle.Start(),"starting the observer twice is idempotent");
            await Task.Delay(140);Check(lifecycle.IsFocused,"observer timer reports native editor focus");
            var disposal=Stopwatch.StartNew();lifecycle.Dispose();Check(disposal.ElapsedMilliseconds<3000,"mouse observer shutdown completes without UI-thread deadlock");
            Check(!lifecycle.Start() && !lifecycle.HandleClick(canvas),"disposed mouse observer cannot restart or queue focus changes");
        }
    }
    async Task WebViewChecks(){
        var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(output,"webview-profile-"+Guid.NewGuid().ToString("N")));
        await web.EnsureCoreWebView2Async(environment);
        var loaded=new TaskCompletionSource<bool>();web.CoreWebView2.NavigationCompleted+=delegate(object sender,CoreWebView2NavigationCompletedEventArgs e){if(e.IsSuccess)loaded.TrySetResult(true);else loaded.TrySetException(new Exception("Private WebView navigation failed"));};
        web.CoreWebView2.NavigateToString("<!doctype html><meta charset=utf-8><div id='prompt' contenteditable='true'>prompt for native focus test</div>");await loaded.Task;
        await HostFocus();web.Focus();await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('prompt').focus();");
        await Wait(()=>IsChild(Handle,NativeFocus()),"native WebView focus");
        Check(IsChild(Handle,NativeFocus()),"real WebView native child owns focus while typing");
        using(var picker=new ReferenceMentionPopup(web,this,()=>guard.IsFocused)){
            var menu=Json.Object("{\"open\":true,\"session\":1,\"active\":0,\"anchor\":{\"x\":100,\"y\":5,\"width\":8,\"height\":18},\"viewport\":{\"width\":"+web.Width+",\"height\":"+web.Height+"},\"items\":[{\"mentionId\":\"current\",\"label\":\"PS\",\"name\":\"current\"},{\"mentionId\":\"1\",\"label\":\"reference 1\",\"name\":\"fixture\"}]}");
            var bounds=Bounds;var beforeFocus=NativeFocus();int dismissals=0;picker.Dismissed+=session=>dismissals++;
            picker.UpdateMenu(menu,"dark");var pickerHandle=picker.Handle;await Task.Delay(260);
            Check(picker.Visible && picker.Handle==pickerHandle && NativeFocus()==beforeFocus && guard.IsFocused,"owned @ popup remains stable with real cross-process SetParent and focus guard");
            Check(Bounds==bounds && !guard.HandleClick(picker.Handle) && NativeFocus()==beforeFocus,"native popup is excluded from canvas focus handoff and never resizes its embedded owner");
            Check(SendMessage(picker.Handle,0x0021,IntPtr.Zero,IntPtr.Zero)==new IntPtr(3),"cross-process embedded popup mouse activation is refused");
            string picked=null;picker.Picked+=(session,id)=>picked=id;
            SendMessage(picker.Handle,0x0201,new IntPtr(1),new IntPtr((48<<16)|90));await Task.Delay(40);
            Check(picked=="current" && !picker.Visible && NativeFocus()==beforeFocus,"native option click reaches the reference callback without taking WebView focus");
            menu["session"]=2;picker.UpdateMenu(menu,"light");await Task.Delay(40);
            Check(picker.Visible && guard.ReleaseTo(canvas),"canvas click can still release focus while the owned menu is open");
            await Wait(()=>!picker.Visible,"owned menu dismisses after actual canvas handoff");Check(dismissals==1,"real canvas handoff closes the menu exactly once without reopening or looping");
        }
        await HostFocus();web.Focus();await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('prompt').focus();");await Wait(()=>IsChild(Handle,NativeFocus()),"restored WebView focus after picker test");
        byte[] keys=new byte[256];keys[17]=0x80;SetKeyboardState(keys);IntPtr destination=NativeFocus();
        PostMessage(destination,0x100,new IntPtr(65),new IntPtr(1));PostMessage(destination,0x101,new IntPtr(65),new IntPtr(0xC0000001));await Task.Delay(180);SetKeyboardState(new byte[256]);
        string selected=await web.CoreWebView2.ExecuteScriptAsync("window.getSelection().toString()");
        Check(selected.Contains("prompt for native focus test"),"Ctrl+A still selects prompt text inside the actual WebView editor");
        Check(guard.ReleaseTo(canvas) && NativeFocus()==canvas,"actual WebView keyboard focus transfers directly to the clicked canvas");
        await web.CoreWebView2.ExecuteScriptAsync("window.getSelection().removeAllRanges()");
        destination=NativeFocus();keys[17]=0x80;SetKeyboardState(keys);PostMessage(destination,0x100,new IntPtr(65),new IntPtr(1));PostMessage(destination,0x101,new IntPtr(65),new IntPtr(0xC0000001));await Task.Delay(100);SetKeyboardState(new byte[256]);
        Check(SendMessage(canvas,0x8020,IntPtr.Zero,IntPtr.Zero).ToInt32()>0,"Ctrl+A key message reaches the separate Photoshop canvas process");
        Check(await web.CoreWebView2.ExecuteScriptAsync("window.getSelection().toString()") == "\"\"","canvas keyboard messages no longer select text in the prompt");
    }
    sealed class Fixture:Form {
        readonly CanvasProbe canvas=new CanvasProbe {BackColor=Color.Gray,Location=new Point(20,20),Size=new Size(500,400)};
        readonly TextBox editor=new TextBox {Text="Photoshop native control",Location=new Point(550,20),Width=200};
        IntPtr dialog;
        internal Fixture(string metadata){Text="Private Photoshop fixture";StartPosition=FormStartPosition.Manual;Location=Point.Empty;ClientSize=new Size(1200,800);ShowInTaskbar=false;Controls.Add(canvas);Controls.Add(editor);Shown+=delegate{dialog=CreateWindowEx(0,"#32770","private test dialog",0x40000000,10,10,150,80,Handle,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);File.WriteAllText(metadata,Handle.ToInt64()+","+canvas.Handle.ToInt64()+","+editor.Handle.ToInt64()+","+dialog.ToInt64());};FormClosed+=delegate{if(dialog!=IntPtr.Zero)DestroyWindow(dialog);};}
        protected override void WndProc(ref Message message){if(message.Msg==ActivateHost){PrivateDesktop();message.Result=IntPtr.Zero;return;}if(message.Msg==FocusCanvas){PrivateDesktop();SetFocus(canvas.Handle);message.Result=IntPtr.Zero;return;}base.WndProc(ref message);}
    }
    sealed class CanvasProbe:Panel {
        int selectAll;
        protected override void WndProc(ref Message message){if(message.Msg==0x100 && message.WParam.ToInt32()==65 && GetKeyState(17)<0)selectAll++;if(message.Msg==0x8020){message.Result=new IntPtr(selectAll);return;}base.WndProc(ref message);}
    }
}
