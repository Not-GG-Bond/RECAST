using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PSAICanvas;
class TaskbarCornerTests {
    class CommandHost : Form {internal int MenuCommand;protected override void WndProc(ref Message m){if(m.Msg==0x111)MenuCommand=(int)m.WParam.ToInt64()&0xffff;base.WndProc(ref m);}}
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [STAThread]static void Main(){Application.EnableVisualStyles();try{Run();}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void Run(){
        var area=new Rectangle(0,0,1200,900);
        foreach(int size in new[]{24,30,36,48}){
            var bar=new Rectangle(200,300,500,170);var close=TaskbarCloseButton.Place(bar,area,size,3);
            Check(close.Bottom<bar.Top && !close.IntersectsWith(bar) && area.Contains(close),"Close is entirely outside the upper right at size "+size);
            close=TaskbarCloseButton.Place(new Rectangle(8,8,500,170),area,size,3);
            Check(close.Left>508 && area.Contains(close),"Close stays reachable beside a taskbar at the top edge "+size);
            close=TaskbarCloseButton.Place(new Rectangle(692,8,500,170),area,size,3);
            Check(close.Right<692 && area.Contains(close),"Close stays outside a taskbar at the upper right viewport edge "+size);
        }
        using(var parent=new CommandHost{StartPosition=FormStartPosition.Manual,Location=new Point(-30000,-30000),ClientSize=new Size(1200,900),ShowInTaskbar=false})
        using(var bar=new Form{FormBorderStyle=FormBorderStyle.None,ClientSize=new Size(500,170),ShowInTaskbar=false}){
            parent.Show();PhotoshopPanelHost.Attach(bar.Handle,parent.Handle);bar.Location=new Point(200,300);bar.Show();Application.DoEvents();
            int clicks=0;using(var close=new TaskbarCloseButton(bar,()=>{clicks++;bar.Hide();})){
                var rect=bar.RectangleToScreen(bar.ClientRectangle);var before=bar.Bounds;var foreground=GetForegroundWindow();
                close.Observe(parent.Handle,true,false,new Point(rect.Left+40,rect.Top+50));Check(!close.Visible,"Editor hover does not reveal or capture close");
                close.Observe(parent.Handle,true,false,new Point(rect.Right-12,rect.Top+2));Application.DoEvents();
                Check(close.Visible && !close.RectangleToScreen(close.ClientRectangle).IntersectsWith(rect),"Approaching the corner reveals an external close button");
                Check(GetForegroundWindow()==foreground && bar.Bounds==before,"Revealing close preserves focus and exact taskbar bounds");
                var button=close.RectangleToScreen(close.ClientRectangle);close.Observe(parent.Handle,true,true,new Point(button.Left+12,button.Top+12));Check(close.Visible,"Crossing to the external button keeps it visible");
                using(var bitmap=new Bitmap(close.Width,close.Height))close.DrawToBitmap(bitmap,close.ClientRectangle);
                close.Observe(parent.Handle,true,false,new Point(rect.Left,rect.Bottom+80));Check(!close.Visible,"Leaving removes close from hit testing");
                close.Observe(parent.Handle,false,false,new Point(rect.Right-12,rect.Top+2));Check(!close.Visible,"Disabled surfaces suppress external close");
                close.Observe(parent.Handle,true,false,new Point(rect.Right-12,rect.Top+2));bar.Location=new Point(300,300);Check(!close.Visible,"Moving immediately removes stale external controls");
                rect=bar.RectangleToScreen(bar.ClientRectangle);close.Observe(parent.Handle,true,false,new Point(rect.Right-12,rect.Top+2));bar.Hide();Check(!close.Visible,"Hiding the taskbar immediately hides close");
                bar.Show();bar.ClientSize=new Size(500,40);rect=bar.RectangleToScreen(bar.ClientRectangle);close.Observe(parent.Handle,true,false,new Point(rect.Right-12,rect.Top+2));Check(close.Visible,"Compact strip uses the same external close");
                typeof(TaskbarCloseButton).GetMethod("OnMouseUp",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(close,new object[]{new MouseEventArgs(MouseButtons.Left,1,12,12,0)});
                Check(clicks==1 && !bar.Visible && !close.Visible && parent.Visible,"Close hides only AI Fill once and leaves the parent running");
                bool rejected=false;try{PropertiesPanelLauncher.Open(parent.Handle,0);}catch{rejected=true;}Check(rejected,"Unresolved menu IDs cannot invoke unrelated application commands");
                PropertiesPanelLauncher.Open(parent.Handle,-20001);Application.DoEvents();Check(parent.MenuCommand==unchecked((ushort)-20001),"Dynamic signed UXP menu command is delivered only to the resolved parent application");
            }
        }
    }
}
