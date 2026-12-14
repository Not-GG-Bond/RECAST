using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PSAICanvas {
// A sibling of the taskbar inside Photoshop, so no transparent padding or
// larger taskbar is needed. It never activates or closes Photoshop.
internal sealed class TaskbarCloseButton : Form {
    readonly Form taskbar;
    readonly Action hideTaskbar;
    bool light;
    IntPtr container;
    internal TaskbarCloseButton(Form taskbar,Action hideTaskbar){
        this.taskbar=taskbar;this.hideTaskbar=hideTaskbar;
        Text=AccessibleName="隐藏 RECAST 任务栏";
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;Cursor=Cursors.Hand;
        taskbar.VisibleChanged+=TaskbarChanged;taskbar.LocationChanged+=TaskbarChanged;taskbar.SizeChanged+=TaskbarChanged;
    }
    protected override bool ShowWithoutActivation{get{return true;}}
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000080;return p;}}
    protected override void WndProc(ref Message m){if(m.Msg==0x21){m.Result=new IntPtr(3);return;}base.WndProc(ref m);}
    void TaskbarChanged(object sender,EventArgs args){if(Visible)Hide();}
    internal static Rectangle Place(Rectangle bar,Rectangle available,int size,int gap){
        int x=Math.Max(available.Left,Math.Min(bar.Right-size,available.Right-size));
        if(bar.Top-size-gap>=available.Top)return new Rectangle(x,bar.Top-size-gap,size,size);
        if(bar.Right+gap+size<=available.Right)return new Rectangle(bar.Right+gap,bar.Top,size,size);
        if(bar.Left-gap-size>=available.Left)return new Rectangle(bar.Left-gap-size,bar.Top,size,size);
        return new Rectangle(x,bar.Bottom+gap,size,size);
    }
    internal void Observe(IntPtr parent,bool allowed,bool useLight,Point pointer){
        if(IsDisposed)return;
        if(!allowed || !taskbar.Visible || parent==IntPtr.Zero){if(Visible)Hide();return;}
        var available=PhotoshopPanelHost.ClientScreenBounds(parent);
        if(available.IsEmpty){if(Visible)Hide();return;}
        float scale=taskbar.DeviceDpi/96f;int size=(int)Math.Round(24*scale),gap=Math.Max(2,(int)Math.Round(3*scale));
        var bar=taskbar.RectangleToScreen(taskbar.ClientRectangle);
        var bounds=Place(bar,available,size,gap);
        if(!available.Contains(bounds)){if(Visible)Hide();return;}
        // Join the external button to a small area just inside its nearest edge.
        var target=bounds;target.Inflate((int)Math.Round(5*scale),(int)Math.Round(5*scale));
        if(bounds.Bottom<=bar.Top)target.Height+=gap+(int)Math.Round(9*scale);
        else if(bounds.Left>=bar.Right){target.X-=gap+(int)Math.Round(9*scale);target.Width+=gap+(int)Math.Round(9*scale);}
        else if(bounds.Right<=bar.Left)target.Width+=gap+(int)Math.Round(9*scale);
        else {target.Y-=gap+(int)Math.Round(9*scale);target.Height+=gap+(int)Math.Round(9*scale);}
        if(!target.Contains(pointer)){if(Visible)Hide();return;}
        if(container!=parent || !PhotoshopPanelHost.IsAttached(Handle,parent)){
            if(!PhotoshopPanelHost.Attach(Handle,parent)){Hide();return;}container=parent;
        }
        var position=PhotoshopPanelHost.ClientPosition(parent,bounds.X,bounds.Y);
        if(Size!=bounds.Size){Size=bounds.Size;using(var path=new GraphicsPath()){path.AddEllipse(0,0,Width,Height);var old=Region;Region=new Region(path);if(old!=null)old.Dispose();}}
        if(Location!=position)Location=position;
        if(light!=useLight){light=useLight;Invalidate();}
        if(!Visible){Show();PhotoshopPanelHost.Front(Handle);}
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        g.Clear(light?Color.White:Color.FromArgb(30,30,30));
        using(var border=new Pen(light?Color.FromArgb(218,218,218):Color.FromArgb(76,76,76)))g.DrawEllipse(border,.5f,.5f,Width-1,Height-1);
        float inset=Width*.35f;
        using(var pen=new Pen(light?Color.FromArgb(76,76,76):Color.FromArgb(220,220,220),Math.Max(1.3f,Width/16f))){pen.StartCap=pen.EndCap=LineCap.Round;g.DrawLine(pen,inset,inset,Width-inset,Height-inset);g.DrawLine(pen,Width-inset,inset,inset,Height-inset);}
    }
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(e.Button==MouseButtons.Left && ClientRectangle.Contains(e.Location)){Hide();hideTaskbar();}}
    protected override void Dispose(bool disposing){if(disposing){taskbar.VisibleChanged-=TaskbarChanged;taskbar.LocationChanged-=TaskbarChanged;taskbar.SizeChanged-=TaskbarChanged;}base.Dispose(disposing);}
}
}
