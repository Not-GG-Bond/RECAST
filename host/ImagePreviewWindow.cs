using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace PSAICanvas {
// One owned viewer in the existing plugin process; no external image program.
public sealed class ImagePreviewWindow : Form {
    static ImagePreviewWindow current;
    readonly PreviewSurface surface;
    readonly FlowLayoutPanel toolbar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=49,Padding=new Padding(12,8,12,7),WrapContents=false};
    readonly Label info=new Label{AutoSize=false,AutoEllipsis=true,Height=32,Padding=new Padding(10,4,0,0)};
    public ImagePreviewWindow(string name,string dataUrl,string theme) {
        using(var stream=new MemoryStream(ApiClient.ReferenceBytes(dataUrl)))using(var image=Image.FromStream(stream)){
            if((long)image.Width*image.Height>64000000)throw new Exception("预览图片超过 6400 万像素。");
            surface=new PreviewSurface(new Bitmap(image));
        }
        Text=string.IsNullOrWhiteSpace(name)?"图片预览":name+" · 图片预览";Font=new Font("Microsoft YaHei UI",9);MinimumSize=new Size(420,300);ClientSize=new Size(900,680);KeyPreview=true;ShowInTaskbar=false;
        Controls.Add(surface);Controls.Add(toolbar);
        Button("−",()=>surface.ZoomAt(.8f,new PointF(surface.Width/2f,surface.Height/2f)));Button("＋",()=>surface.ZoomAt(1.25f,new PointF(surface.Width/2f,surface.Height/2f)));
        Button("适应窗口",()=>surface.Fit());Button("100%",()=>surface.Actual());toolbar.Controls.Add(info);
        toolbar.Layout+=(s,e)=>{int used=toolbar.Padding.Horizontal+info.Margin.Horizontal;foreach(Control c in toolbar.Controls)if(c!=info)used+=c.Width+c.Margin.Horizontal;int available=Math.Max(0,toolbar.ClientSize.Width-used);if(info.Width!=available)info.Width=available;};
        surface.Changed+=()=>info.Text=surface.ImageWidth+" × "+surface.ImageHeight+"  ·  "+Math.Round(surface.Zoom*100)+"%";
        KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;Close();}else if(e.KeyCode==Keys.D0){e.SuppressKeyPress=true;surface.Fit();}else if(e.KeyCode==Keys.Add || e.KeyCode==Keys.Oemplus){e.SuppressKeyPress=true;surface.ZoomAt(1.25f,new PointF(surface.Width/2f,surface.Height/2f));}else if(e.KeyCode==Keys.Subtract || e.KeyCode==Keys.OemMinus){e.SuppressKeyPress=true;surface.ZoomAt(.8f,new PointF(surface.Width/2f,surface.Height/2f));}};
        ApplyTheme(theme);Shown+=(s,e)=>{surface.Fit();surface.Focus();};
    }
    void Button(string text,Action click){var button=new PreviewButton{Text=text,AccessibleName=text,AutoSize=false,Width=text.Length<=2?34:text=="100%"?56:82,Height=32,Margin=new Padding(2,0,2,0),TabStop=true};button.Click+=(s,e)=>click();toolbar.Controls.Add(button);}
    void ApplyTheme(string theme){bool light=theme=="light";BackColor=light?Color.FromArgb(241,241,244):Color.FromArgb(32,32,35);toolbar.BackColor=light?Color.FromArgb(253,253,251):Color.FromArgb(57,58,59);ForeColor=light?Color.FromArgb(29,29,31):Color.FromArgb(245,245,247);info.ForeColor=light?Color.FromArgb(94,94,100):Color.FromArgb(190,190,196);surface.BackColor=BackColor;foreach(Control control in toolbar.Controls){var button=control as PreviewButton;if(button!=null)button.Theme(light);else control.BackColor=toolbar.BackColor;}surface.Invalidate();}
    public static void UpdateTheme(string theme){if(current!=null && !current.IsDisposed)current.ApplyTheme(theme);}
    public static object ShowImage(Form owner,string folder,string name,string dataUrl){
        var next=new ImagePreviewWindow(name,dataUrl,InterfacePreferences.GetTheme(folder));
        if(current!=null && !current.IsDisposed)current.Close();current=next;
        var work=Screen.FromControl(owner).WorkingArea;next.Size=new Size(Math.Min(next.Width,work.Width-48),Math.Min(next.Height,work.Height-48));next.StartPosition=FormStartPosition.Manual;
        next.Location=new Point(work.Left+(work.Width-next.Width)/2,work.Top+(work.Height-next.Height)/2);next.Show(owner);
        next.FormClosed+=(s,e)=>{if(current==next)current=null;};return new{opened=true,width=next.surface.ImageWidth,height=next.surface.ImageHeight};
    }
    protected override void Dispose(bool disposing){try{if(disposing && surface!=null)surface.Dispose();}finally{base.Dispose(disposing);}}
    public sealed class PreviewSurface : Control {
        readonly Bitmap image;
        float scale=1,x,y;bool fit=true,dragging;Point previous;
        public event Action Changed;
        public int ImageWidth{get{return image.Width;}}public int ImageHeight{get{return image.Height;}}public float Zoom{get{return scale;}}
        public PreviewSurface(Bitmap bitmap){image=bitmap;Dock=DockStyle.Fill;DoubleBuffered=true;SetStyle(ControlStyles.Selectable,true);TabStop=true;Cursor=Cursors.Hand;Resize+=(s,e)=>{if(fit)Fit();};MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left){Focus();dragging=true;previous=e.Location;Capture=true;}};MouseMove+=(s,e)=>{if(dragging){fit=false;x+=e.X-previous.X;y+=e.Y-previous.Y;previous=e.Location;Invalidate();}};MouseUp+=(s,e)=>{dragging=false;Capture=false;};MouseWheel+=(s,e)=>ZoomAt(e.Delta>0?1.25f:.8f,e.Location);DoubleClick+=(s,e)=>{if(fit)Actual();else Fit();};}
        void Notify(){Invalidate();var changed=Changed;if(changed!=null)changed();}
        public void Fit(){fit=true;scale=Math.Max(.001f,Math.Min(1,Math.Min(Math.Max(1,Width-32)/(float)image.Width,Math.Max(1,Height-32)/(float)image.Height)));x=(Width-image.Width*scale)/2;y=(Height-image.Height*scale)/2;Notify();}
        public void Actual(){fit=false;scale=1;x=(Width-image.Width)/2f;y=(Height-image.Height)/2f;Notify();}
        public void ZoomAt(float multiplier,PointF point){float next=Math.Max(.01f,Math.Min(16,scale*multiplier));x=point.X-(point.X-x)*next/scale;y=point.Y-(point.Y-y)*next/scale;scale=next;fit=false;Notify();}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.InterpolationMode=scale>=1?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBicubic;e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;using(var check=new Bitmap(16,16)){using(var g=Graphics.FromImage(check)){g.Clear(Color.FromArgb(174,174,179));g.FillRectangle(Brushes.LightGray,0,0,8,8);g.FillRectangle(Brushes.LightGray,8,8,8,8);}using(var brush=new TextureBrush(check,WrapMode.Tile))e.Graphics.FillRectangle(brush,x,y,image.Width*scale,image.Height*scale);}e.Graphics.DrawImage(image,new RectangleF(x,y,image.Width*scale,image.Height*scale));}
        protected override void Dispose(bool disposing){if(disposing)image.Dispose();base.Dispose(disposing);}
    }
}
}
