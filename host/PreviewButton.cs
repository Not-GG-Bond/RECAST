using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PSAICanvas {
// Small native counterpart to the shared WebView controls. The timer exists
// only during a hover transition and is disposed with this owned viewer.
public sealed class PreviewButton : Button {
    readonly Timer motion=new Timer{Interval=16};
    bool hover,down,light;float blend;
    public PreviewButton(){
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        Cursor=Cursors.Hand;
        motion.Tick+=delegate{float target=hover?1:0;blend+=(target-blend)*.32f;if(Math.Abs(target-blend)<.02f){blend=target;motion.Stop();}Invalidate();};
    }
    public void Theme(bool value){light=value;BackColor=value?Color.FromArgb(253,253,251):Color.FromArgb(57,58,59);ForeColor=value?Color.FromArgb(29,29,31):Color.FromArgb(245,245,247);Invalidate();}
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;UpdateHover();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;down=false;UpdateHover();}
    void UpdateHover(){if(SystemInformation.IsMenuAnimationEnabled){motion.Start();return;}motion.Stop();blend=hover?1:0;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){down=true;Invalidate();}}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);down=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
        var r=new RectangleF(1,1,Width-2,Height-2);
        using(var p=Round(r,8)){
            var color=light?Color.Black:Color.White;
            using(var fill=new SolidBrush(Color.FromArgb((int)((light?11:18)+(down?28:18*blend)),color)))g.FillPath(fill,p);
            if(Focused)using(var pen=new Pen(light?Color.FromArgb(57,102,75):Color.FromArgb(169,207,189),1.5f))g.DrawPath(pen,p);
        }
        var ink=Enabled?ForeColor:Color.FromArgb(light?146:132,light?146:132,light?150:138);
        if(Text=="−" || Text=="＋"){
            float x=Width/2f,y=Height/2f;using(var pen=new Pen(ink,1.75f)){pen.StartCap=pen.EndCap=LineCap.Round;g.DrawLine(pen,x-5,y,x+5,y);if(Text=="＋")g.DrawLine(pen,x,y-5,x,y+5);}
        }else TextRenderer.DrawText(g,Text,Font,new Rectangle(0,0,Width,Height),ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
    }
    static GraphicsPath Round(RectangleF r,float radius){float d=radius*2;var p=new GraphicsPath();p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;}
    protected override void Dispose(bool disposing){if(disposing)motion.Dispose();base.Dispose(disposing);}
}
}
