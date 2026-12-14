using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PSAICanvas;
class PanelHostTests {
    [StructLayout(LayoutKind.Sequential)]struct LastInput {public uint Size,Time;}
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern IntPtr SetParent(IntPtr child,IntPtr parent);
    class Probe:Form {
        public int PositionRequests;
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override void WndProc(ref Message message){if(message.Msg==0x46)PositionRequests++;base.WndProc(ref message);}
        public void Rebuild(){RecreateHandle();}
    }
    static void Check(bool value,string name){Console.WriteLine((value?"PASS: ":"FAIL: ")+name);if(!value)throw new Exception(name);}
    static uint InputTime(){var input=new LastInput{Size=(uint)Marshal.SizeOf(typeof(LastInput))};GetLastInputInfo(ref input);return input.Time;}
    static void CheckFocus(IntPtr before,uint time,string name){if(InputTime()!=time)Console.WriteLine("SKIP: user input changed focus during window test");else Check(GetForegroundWindow()==before,name);}
    [STAThread]static void Main(){try{Run();}catch(Exception ex){Console.WriteLine("FAIL: "+ex.Message);Environment.Exit(1);}}
    static void Run(){
        using(var root=new Probe{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-32000,-32000),Size=new Size(400,200)})
        using(var panel=new Probe{ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,Size=new Size(100,40)})
        using(var popup=new Probe{ShowInTaskbar=false})using(var unrelated=new Probe{ShowInTaskbar=false}){
            root.Show();Application.DoEvents();IntPtr before=GetForegroundWindow();uint time=InputTime();
            Check(PhotoshopPanelHost.Attach(panel.Handle,root.Handle),"panel attaches as a native child");
            panel.Show();PhotoshopPanelHost.Front(panel.Handle);Application.DoEvents();
            Check(IsWindowVisible(panel.Handle),"embedded panel remains visible while another application owns focus");CheckFocus(before,time,"showing a background child does not activate its parent");
            ShowWindow(panel.Handle,0);Check(!IsWindowVisible(panel.Handle),"native hide reproduces the missing panel");
            PhotoshopPanelHost.Front(panel.Handle);Check(IsWindowVisible(panel.Handle),"native visibility recovers regardless of cached WinForms state");
            int beforePoll=panel.PositionRequests;
            for(int tick=0;tick<100;tick++)PhotoshopPanelHost.Front(panel.Handle);
            Check(panel.PositionRequests==beforePoll,"100 idle ticks issue no native reposition for an already visible top child");
            SetParent(panel.Handle,IntPtr.Zero);Check(!PhotoshopPanelHost.IsAttached(panel.Handle,root.Handle),"lost native parent is detected");
            Check(PhotoshopPanelHost.Attach(panel.Handle,root.Handle),"lost native parent is repaired");
            panel.Rebuild();Check(!PhotoshopPanelHost.IsAttached(panel.Handle,root.Handle),"recreated HWND requires attachment repair");before=GetForegroundWindow();time=InputTime();
            Check(PhotoshopPanelHost.Attach(panel.Handle,root.Handle),"recreated HWND reattaches");PhotoshopPanelHost.Front(panel.Handle);
            Check(IsWindowVisible(panel.Handle),"recreated panel returns to view");CheckFocus(before,time,"reattachment does not take foreground focus");
            popup.Owner=root;
            Check(PhotoshopPanelHost.RelatedWindow(popup.Handle,root.Handle,panel.Handle),"Photoshop-owned popups belong to the panel's window group");
            Check(!PhotoshopPanelHost.RelatedWindow(unrelated.Handle,root.Handle,panel.Handle),"unrelated windows do not belong to the fallback popup group");
            Rectangle client=new Rectangle(100,100,1280,720),work=new Rectangle(0,0,2560,1440);var size=new Size(820,100);
            var position=PhotoshopPanelHost.ClampPosition(client,work,size,new Point(2000,1300));
            Check(position.X>=client.Left && position.X+size.Width<=client.Right && position.Y>=client.Top && position.Y+size.Height<=client.Bottom,"resizing Photoshop cannot strand the panel outside its client area");
            client=new Rectangle(-1800,50,1200,800);work=new Rectangle(-1920,0,1920,1080);position=PhotoshopPanelHost.ClampPosition(client,work,size,new Point(2000,2000));
            Check(position.X>=client.Left && position.X+size.Width<=client.Right && position.Y+size.Height<=client.Bottom,"monitor changes keep the panel inside Photoshop");
        }
    }
}
