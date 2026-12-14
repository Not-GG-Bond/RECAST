using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PSAICanvas;
class RedrawScopeTests {
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr window,uint flags);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool InvalidateRect(IntPtr window,IntPtr rect,bool erase);
    [DllImport("user32.dll")]static extern bool UpdateWindow(IntPtr window);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr wparam,IntPtr lparam);
    sealed class ProbeForm:Form {
        public int Stops,Starts;
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override void WndProc(ref Message message){if(message.Msg==0xB){if(message.WParam==IntPtr.Zero)Stops++;else Starts++;}base.WndProc(ref message);}
    }
    sealed class ProbeControl:Control {
        public int Stops,Starts;
        protected override void WndProc(ref Message message){if(message.Msg==0xB){if(message.WParam==IntPtr.Zero)Stops++;else Starts++;}base.WndProc(ref message);}
    }
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void WaitClosed(PhotoshopRedrawScope scope){var until=Stopwatch.StartNew();while(scope.Window!=IntPtr.Zero && until.ElapsedMilliseconds<2500)Thread.Sleep(10);Check(scope.Window==IntPtr.Zero,"snapshot shield closes without pumping the Photoshop caller's UI");}
    static void WaitVisible(PhotoshopRedrawScope scope,bool visible){var until=Stopwatch.StartNew();while(scope.Window!=IntPtr.Zero && IsWindowVisible(scope.Window)!=visible && until.ElapsedMilliseconds<2000)Thread.Sleep(10);Check(scope.Window!=IntPtr.Zero && IsWindowVisible(scope.Window)==visible,visible?"returning Photoshop foreground resumes the original frame before the script ends":"background focus hides the frame without destroying an active transaction");}
    static Bitmap Frame(){var image=new Bitmap(40,40);using(var g=Graphics.FromImage(image))g.Clear(Color.MediumPurple);return image;}
    static void PaintCheck(IntPtr window){
        // Render only the supplied test bitmap through this process's own HWND;
        // no desktop or Photoshop pixels are read by this test.
        using(var image=new Bitmap(40,40))using(var graphics=Graphics.FromImage(image)){
            IntPtr dc=graphics.GetHdc();try{SendMessage(window,0x318,dc,new IntPtr(4));}finally{graphics.ReleaseHdc(dc);}
            Check(image.GetPixel(20,20).ToArgb()==Color.MediumPurple.ToArgb(),"the independent shield thread paints the supplied frame while its caller does not pump messages");
        }
    }
    static bool Above(IntPtr upper,IntPtr lower){for(var w=GetWindow(lower,3);w!=IntPtr.Zero;w=GetWindow(w,3))if(w==upper)return true;return false;}
    [STAThread]static void Main(){try{Run();}catch(Exception ex){Console.WriteLine("FAIL: "+ex.GetType().Name+": "+ex.Message);Environment.ExitCode=1;}}
    static void Run(){
        using(var form=new ProbeForm{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-32000,-32000),Size=new Size(40,40)})
        using(var visible=new ProbeControl{Dock=DockStyle.Fill})using(var hidden=new ProbeControl{Visible=false}) {
            form.Controls.Add(visible);form.Controls.Add(hidden);form.Show();Application.DoEvents();uint pid=(uint)Process.GetCurrentProcess().Id;
            using(var owned=new ProbeForm{Owner=form,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-31900,-31900),Size=new Size(20,20)})
            using(var unrelated=new ProbeForm{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-31800,-31800),Size=new Size(20,20)}){
                owned.Show();unrelated.Show();
                Check(PhotoshopRedrawScope.RelatedForeground(form.Handle,form.Handle) && PhotoshopRedrawScope.RelatedForeground(visible.Handle,form.Handle) && PhotoshopRedrawScope.RelatedForeground(owned.Handle,form.Handle),"native taskbar children and owned-popup fallback/Photoshop progress windows share the correct root owner");
                Check(!PhotoshopRedrawScope.RelatedForeground(unrelated.Handle,form.Handle) && !PhotoshopRedrawScope.RelatedForeground(IntPtr.Zero,form.Handle),"an unrelated foreground window cannot be mistaken for a Photoshop surface");
                Check(PhotoshopRedrawScope.PhotoshopForeground(unrelated.Handle,form.Handle,pid),"detached Photoshop document and progress windows are recognized by server process even without an owner chain");
                Check(!PhotoshopRedrawScope.PhotoshopForeground(unrelated.Handle,form.Handle,pid+100000),"a window in another process cannot keep the Photoshop shield alive");
                owned.Close();unrelated.Close();
            }
            bool reentered=false;form.BeginInvoke((Action)delegate{reentered=true;});
            var scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());
            Check(!reentered,"shield initialization never pumps pending host callbacks into a running Photoshop script");
            Check(scope.Window!=IntPtr.Zero && GetWindow(scope.Window,4)!=form.Handle && GetAncestor(scope.Window,2)==scope.Window,"last frame is a non-activating popup outside Photoshop's child paint tree and input queue");
            Check(IsWindowVisible(form.Handle) && form.Stops==0 && visible.Stops==0 && hidden.Stops==0,"snapshot never disables GPU/window redraw or removes Photoshop visibility");
            uint shieldPid,rootPid;
            Check(GetWindowThreadProcessId(scope.Window,out shieldPid)!=GetWindowThreadProcessId(form.Handle,out rootPid) && shieldPid==pid,"snapshot owns a different UI thread in the same plugin process");
            Check((GetWindowLong(scope.Window,-20)&0x080800A0)==0x080800A0,"snapshot is non-activating, absent from the taskbar, and layered for cross-thread input pass-through");
            Check((GetWindowLong(scope.Window,-20)&8)!=0,"snapshot enters the topmost band before Photoshop can raise its document window");
            SetWindowPos(form.Handle,IntPtr.Zero,0,0,0,0,0x0013);
            Check(Above(scope.Window,form.Handle),"raising the Photoshop root during Open or Place cannot cover its visible-frame protection");
            InvalidateRect(scope.Window,IntPtr.Zero,true);UpdateWindow(scope.Window);PaintCheck(scope.Window);
            var nested=new PhotoshopRedrawScope(form.Handle,pid,Frame());var firstWindow=scope.Window;
            Check(nested.Window==firstWindow,"nested snapshot scopes reuse a single original frame");
            scope.Dispose();Thread.Sleep(220);
            Check(nested.Window==firstWindow,"releasing an outer scope cannot uncover an active nested script");
            nested.Dispose();
            using(var next=new PhotoshopRedrawScope(form.Handle,pid,Frame())){
                Check(next.Window==firstWindow,"consecutive scripts reuse the settling frame without an uncover/recapture flash");
                var disposeThread=new Thread(next.Dispose);disposeThread.Start();disposeThread.Join();next.Dispose();
            }
            scope.Dispose();WaitClosed(scope);
            using(var transaction=new PhotoshopRedrawScope(form.Handle,pid,Frame())){
                var frame=transaction.Window;
                using(var preset=new PhotoshopRedrawScope(form.Handle,pid,Frame()))Check(preset.Window==frame,"preset uses the return transaction frame");
                Thread.Sleep(350);
                using(var save=new PhotoshopRedrawScope(form.Handle,pid,Frame()))Check(save.Window==frame,"slow PSD file commit cannot uncover or recapture a different document between scripts");
                Thread.Sleep(350);
                using(var place=new PhotoshopRedrawScope(form.Handle,pid,Frame()))Check(place.Window==frame,"final placement retains the same frame after both phase gaps exceed the old settle timeout");
                scope=transaction;
            }
            WaitClosed(scope);
            Check(form.Starts==0 && !hidden.Visible,"normal cleanup leaves original visibility and repaint untouched");
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());
            try{using(scope)throw new InvalidOperationException();}catch(InvalidOperationException){}
            WaitClosed(scope);
            using(var other=new PhotoshopRedrawScope(form.Handle,pid+100000,Frame()))Check(other.Window==IntPtr.Zero,"unrelated process windows cannot be shielded");
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());
            Thread.Sleep(10500);
            Check(scope.Window!=IntPtr.Zero,"an active script longer than the former 10-second watchdog remains shielded even when its caller is blocked");
            PaintCheck(scope.Window);scope.Dispose();WaitClosed(scope);
            int foreground=1;
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame(),160,delegate{return Thread.VolatileRead(ref foreground)==1;});
            var focusFrame=scope.Window;
            Thread.VolatileWrite(ref foreground,0);
            WaitVisible(scope,false);
            Thread.Sleep(350);
            using(var background=new PhotoshopRedrawScope(form.Handle,pid,Frame(),160,delegate{return false;}))Check(background.Window==focusFrame,"nested work while background keeps the original capture rather than discarding it or recapturing a temporary document");
            for(int repeat=0;repeat<3;repeat++){
                Thread.VolatileWrite(ref foreground,1);WaitVisible(scope,true);Check(scope.Window==focusFrame,"the same captured frame survives repeated foreground transitions");
                Thread.Sleep(80);Check((GetWindowLong(scope.Window,-20)&8)!=0 && Above(scope.Window,form.Handle),"Show/Hide and the independent message loop preserve the managed and native topmost state");
                Thread.VolatileWrite(ref foreground,0);WaitVisible(scope,false);
            }
            scope.Dispose();WaitClosed(scope);
            Check(form.Stops==0 && form.Starts==0,"background transitions never disable Photoshop redraw");
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());
            SetWindowPos(scope.Window,new IntPtr(-2),0,0,0,0,0x0013);Thread.Sleep(120);
            Check((GetWindowLong(scope.Window,-20)&8)!=0 && Above(scope.Window,form.Handle),"a later native z-order demotion is repaired while the caller remains blocked");scope.Dispose();WaitClosed(scope);
            foreground=0;
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame(),160,delegate{return Thread.VolatileRead(ref foreground)==1;});
            WaitVisible(scope,false);Thread.VolatileWrite(ref foreground,1);WaitVisible(scope,true);scope.Dispose();WaitClosed(scope);
            foreground=0;scope=new PhotoshopRedrawScope(form.Handle,pid,Frame(),160,delegate{return false;});WaitVisible(scope,false);scope.Dispose();WaitClosed(scope);
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());var beforeMove=scope.Window;form.Left-=20;
            using(var moved=new PhotoshopRedrawScope(form.Handle,pid,Frame()))Check(moved.Window!=IntPtr.Zero && moved.Window!=beforeMove,"scope acquisition immediately rejects old geometry and creates a frame at the new root location");
            WaitClosed(scope);scope.Dispose();Thread.Sleep(200);
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());form.Enabled=false;Thread.Sleep(220);
            Check(scope.Window!=IntPtr.Zero,"noninteractive progress temporarily disabling the root does not uncover an active script");
            using(var disabled=new PhotoshopRedrawScope(form.Handle,pid,Frame()))Check(disabled.Window==IntPtr.Zero,"new snapshots are skipped when the root was already modal before the operation");form.Enabled=true;scope.Dispose();WaitClosed(scope);
            using(var started=new ManualResetEvent(false))using(var release=new ManualResetEvent(false)){
                int checks=0;
                scope=new PhotoshopRedrawScope(form.Handle,pid,Frame(),160,delegate{Interlocked.Increment(ref checks);started.Set();release.WaitOne(5000);return true;});
                Check(started.WaitOne(0) && scope.Window==IntPtr.Zero,"slow shield startup times out without blocking script execution or showing a partial frame");
                release.Set();Thread.Sleep(250);Check(scope.Window==IntPtr.Zero && Thread.VolatileRead(ref checks)==1,"a startup finishing after the deadline cannot display a late popup");scope.Dispose();
            }
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());form.Width+=20;WaitClosed(scope);scope.Dispose();
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());form.Left-=20;WaitClosed(scope);scope.Dispose();
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());form.Hide();WaitClosed(scope);scope.Dispose();form.Show();
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());form.WindowState=FormWindowState.Minimized;WaitClosed(scope);scope.Dispose();form.WindowState=FormWindowState.Normal;
            scope=new PhotoshopRedrawScope(form.Handle,pid,Frame());
            form.Close();
            WaitClosed(scope);scope.Dispose();
            Check(form.Stops==0 && form.Starts==0,"root resize, movement, hiding, minimizing and destruction independently clean up the shield");
        }
    }
}
