using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PSAICanvas {
// One nonactivating, owned surface in the existing plugin process. It can draw
// above an embedded WebView without changing that WebView's size or input focus.
public sealed class ReferenceMentionPopup : Form {
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    sealed class Item { internal string Id,Label,Name,Source; internal Bitmap Image; }
    readonly Control editor;
    readonly Form parent;
    readonly Func<bool> inputActive;
    readonly Timer watch=new Timer{Interval=100};
    readonly List<Item> items=new List<Item>();
    RectangleF anchor;
    SizeF viewport;
    long session,retiredSession;
    int active,first,visibleRows;
    bool light,updating;
    float scale=1;
    Size regionSize;
    float regionScale;
    public event Action<long,string> Picked,Hovered;
    public event Action<long> Dismissed;
    public long Session {get{return session;}}
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000080;return p;}}
    protected override void WndProc(ref Message message){if(message.Msg==0x0021){message.Result=new IntPtr(3);return;}base.WndProc(ref message);}
    public ReferenceMentionPopup(Control editor,Form owner,Func<bool> inputActive){
        if(editor==null || owner==null || inputActive==null)throw new ArgumentNullException();
        this.editor=editor;parent=owner;this.inputActive=inputActive;
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
        Text="引用图像";AccessibleName=Text;AccessibleRole=AccessibleRole.List;DoubleBuffered=true;Cursor=Cursors.Hand;
        watch.Tick+=delegate{if(!parent.Visible || !inputActive())Dismiss();};
        parent.LocationChanged+=ParentMoved;parent.SizeChanged+=ParentMoved;parent.VisibleChanged+=ParentVisibility;
    }
    static double Number(Dictionary<string,object> data,string name){double n;return data!=null && data.ContainsKey(name) && Double.TryParse(Convert.ToString(data[name],System.Globalization.CultureInfo.InvariantCulture),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out n) && !Double.IsNaN(n) && !Double.IsInfinity(n)?n:Double.NaN;}
    public void UpdateMenu(Dictionary<string,object> data,string theme){
        long incoming; if(!Int64.TryParse(Json.Str(data,"session"),out incoming) || incoming<1 || incoming<session || incoming<=retiredSession)return;
        if(!Json.Bool(data,"open")){session=incoming;retiredSession=incoming;HideMenu();return;}
        var box=data.ContainsKey("anchor")?data["anchor"] as Dictionary<string,object>:null;
        var view=data.ContainsKey("viewport")?data["viewport"] as Dictionary<string,object>:null;
        double x=Number(box,"x"),y=Number(box,"y"),w=Number(box,"width"),h=Number(box,"height"),vw=Number(view,"width"),vh=Number(view,"height");
        if(!(vw>0 && vh>0 && vw<=32768 && vh<=32768 && x>=0 && x<vw && y>=0 && y<vh && w>0 && w<=vw && h>0 && h<=vh)){Dismiss();return;}
        if(!parent.Visible || !inputActive()){session=incoming;Dismiss();return;}
        bool fresh=incoming!=session;session=incoming;anchor=new RectangleF((float)x,(float)y,(float)w,(float)h);viewport=new SizeF((float)vw,(float)vh);
        var next=new List<Item>();
        foreach(var raw in Json.Array(data,"items")){
            var value=raw as Dictionary<string,object>;if(value==null)continue;
            string id=Json.Str(value,"mentionId"),source=Json.Str(value,"thumbnail"),label=Json.Str(value,"label"),name=Json.Str(value,"name");
            if(id.Length==0 || next.Any(existing=>existing.Id==id))continue;
            var item=items.FirstOrDefault(existing=>existing.Id==id && existing.Source==source);
            if(item==null)item=new Item{Id=id,Source=source,Image=DecodeThumbnail(source)};
            item.Label=label.Length>128?label.Substring(0,128):label;item.Name=name.Length>240?name.Substring(0,240):name;next.Add(item);
        }
        bool changed=next.Count!=items.Count || !next.Select(item=>item.Id).SequenceEqual(items.Select(item=>item.Id));
        int nextActive=Math.Max(0,Math.Min(next.Count-1,(int)NumberOrZero(data,"active")));bool selectionChanged=fresh || changed || active!=nextActive;
        foreach(var old in items)if(!next.Contains(old) && old.Image!=null)old.Image.Dispose();
        items.Clear();items.AddRange(next);if(fresh)first=0;
        active=nextActive;light=theme=="light";
        Reposition();if(selectionChanged)EnsureActiveVisible();else first=Math.Max(0,Math.Min(first,Math.Max(0,items.Count-visibleRows)));Invalidate();
        if(!Visible){Show(parent);BringForward();watch.Start();}
    }
    static double NumberOrZero(Dictionary<string,object> value,string key){double n=Number(value,key);return Double.IsNaN(n)?0:Math.Max(-100000,Math.Min(100000,n));}
    static Bitmap DecodeThumbnail(string source){
        // The editor sends tiny previews, never full reference files. Keep a
        // strict bound even if a malformed page message reaches this surface.
        if(source==null || !source.StartsWith("data:image/png;base64,",StringComparison.Ordinal) || source.Length>65536)return null;
        try{using(var stream=new MemoryStream(Convert.FromBase64String(source.Substring(22))))using(var bitmap=Image.FromStream(stream)){
            if(bitmap.Width<1 || bitmap.Height<1 || bitmap.Width>128 || bitmap.Height>128)return null;return new Bitmap(bitmap);
        }}catch(ArgumentException){return null;}catch(FormatException){return null;}catch(ExternalException){return null;}catch(OutOfMemoryException){return null;}
    }
    public static Rectangle Place(Rectangle anchor,Size size,Rectangle work,int gap){
        int width=Math.Min(size.Width,work.Width),height=Math.Min(size.Height,work.Height);
        int x=Math.Max(work.Left,Math.Min(anchor.Left-10,work.Right-width));
        int above=anchor.Top-gap-height,below=anchor.Bottom+gap;
        int y=above>=work.Top?above:below+height<=work.Bottom?below:Math.Max(work.Top,Math.Min(above,work.Bottom-height));
        return new Rectangle(x,y,width,height);
    }
    public void Reposition(){
        if(updating || viewport.Width<=0 || editor.IsDisposed || !editor.IsHandleCreated)return;
        updating=true;
        try{
            float sx=editor.ClientSize.Width/viewport.Width,sy=editor.ClientSize.Height/viewport.Height;
            scale=Math.Max(.5f,Math.Min(4,sx));
            var point=editor.PointToScreen(new Point((int)Math.Round(anchor.X*sx),(int)Math.Round(anchor.Y*sy)));
            var target=new Rectangle(point,new Size(Math.Max(1,(int)Math.Round(anchor.Width*sx)),Math.Max(1,(int)Math.Round(anchor.Height*sy))));
            var work=Screen.FromRectangle(target).WorkingArea;int row=Math.Max(1,(int)Math.Round(38*scale));
            visibleRows=Math.Max(1,Math.Min(6,Math.Min(Math.Max(1,items.Count),(work.Height-(int)(44*scale))/row)));
            var desired=new Size((int)Math.Round(300*scale),(int)Math.Round(40*scale)+visibleRows*row);
            Bounds=Place(target,desired,work,(int)Math.Round(7*scale));
            if(regionSize!=Size || regionScale!=scale){using(var path=Round(new RectangleF(0,0,Width,Height),14*scale)){var old=Region;Region=new Region(path);if(old!=null)old.Dispose();}regionSize=Size;regionScale=scale;}
            if(Visible)BringForward();
        }finally{updating=false;}
    }
    public void BringForward(){if(Visible)SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x0213);}
    void ParentMoved(object sender,EventArgs e){if(Visible)Reposition();}
    void ParentVisibility(object sender,EventArgs e){if(!parent.Visible)Dismiss();}
    public void SetTheme(string theme){light=theme=="light";Invalidate();}
    void EnsureActiveVisible(){if(active<first)first=active;if(active>=first+visibleRows)first=active-visibleRows+1;first=Math.Max(0,Math.Min(first,Math.Max(0,items.Count-visibleRows)));}
    int RowAt(Point point){int row=(int)Math.Floor((point.Y/scale-32)/38);return point.X>=6*scale && point.X<Width-6*scale && row>=0 && row<visibleRows && first+row<items.Count?first+row:-1;}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);int row=RowAt(e.Location);if(row<0 || row==active)return;active=row;Invalidate();var callback=Hovered;if(callback!=null)callback(session,items[row].Id);}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;int row=RowAt(e.Location);if(row<0)return;long chosenSession=session;string id=items[row].Id;retiredSession=Math.Max(retiredSession,session);HideMenu();var callback=Picked;if(callback!=null)callback(chosenSession,id);}
    protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);first=Math.Max(0,Math.Min(Math.Max(0,items.Count-visibleRows),first+(e.Delta>0?-1:1)*Math.Max(1,Math.Abs(e.Delta)/120)));Invalidate();}
    public void Dismiss(){if(!Visible && session<=retiredSession)return;long closed=session;retiredSession=Math.Max(retiredSession,session);HideMenu();var callback=Dismissed;if(callback!=null && closed>0)callback(closed);}
    void HideMenu(){watch.Stop();if(Visible)Hide();}
    static GraphicsPath Round(RectangleF r,float radius){float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));var path=new GraphicsPath();path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(scale,scale);float width=Width/scale,height=Height/scale;
        using(var background=new SolidBrush(light?Color.White:Color.FromArgb(55,55,55)))g.FillRectangle(background,0,0,width,height);
        using(var border=new Pen(light?Color.FromArgb(231,231,234):Color.FromArgb(81,81,81)))using(var path=Round(new RectangleF(.5f,.5f,width-1,height-1),14))g.DrawPath(border,path);
        Color text=light?Color.FromArgb(29,29,31):Color.FromArgb(245,245,247),muted=light?Color.FromArgb(110,110,115):Color.FromArgb(194,194,194);
        using(var title=new Font("Microsoft YaHei UI",11,FontStyle.Bold,GraphicsUnit.Pixel))using(var small=new Font("Microsoft YaHei UI",9.5f,FontStyle.Regular,GraphicsUnit.Pixel))using(var titleBrush=new SolidBrush(text))using(var mutedBrush=new SolidBrush(muted))using(var ellipsis=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap}){
            g.DrawString("引用图像",title,titleBrush,new PointF(12,10));g.DrawString("↑↓ 选择 · Enter 确认 · Esc 收起",small,mutedBrush,new PointF(76,11));
            if(items.Count==0)g.DrawString("没有匹配的参考图",small,mutedBrush,new PointF(13,43));
            for(int row=0;row<visibleRows && first+row<items.Count;row++){
                var item=items[first+row];float top=32+row*38;
                if(first+row==active)using(var fill=new SolidBrush(light?Color.FromArgb(242,242,245):Color.FromArgb(77,77,77)))using(var path=Round(new RectangleF(7,top,width-14,36),10))g.FillPath(fill,path);
                using(var fill=new SolidBrush(light?Color.FromArgb(239,239,242):Color.FromArgb(28,28,30)))using(var path=Round(new RectangleF(13,top+4,34,28),6))g.FillPath(fill,path);
                if(item.Image!=null){float fit=Math.Min(34f/item.Image.Width,28f/item.Image.Height);g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(item.Image,new RectangleF(13+(34-item.Image.Width*fit)/2,top+4+(28-item.Image.Height*fit)/2,item.Image.Width*fit,item.Image.Height*fit));}
                else g.DrawString(item.Id=="current"?"PS":"图",small,mutedBrush,new PointF(20,top+10));
                g.DrawString(item.Label,title,titleBrush,new RectangleF(56,top+3,width-77,17),ellipsis);g.DrawString(item.Name,small,mutedBrush,new RectangleF(56,top+19,width-77,15),ellipsis);
            }
            if(items.Count>visibleRows){float track=visibleRows*38,thumb=Math.Max(14,track*visibleRows/items.Count),top=32+(track-thumb)*first/Math.Max(1,items.Count-visibleRows);using(var fill=new SolidBrush(light?Color.FromArgb(135,149,170):Color.FromArgb(127,136,153)))g.FillRectangle(fill,width-6,top,2,thumb);}
        }
    }
    protected override void Dispose(bool disposing){if(disposing){watch.Dispose();parent.LocationChanged-=ParentMoved;parent.SizeChanged-=ParentMoved;parent.VisibleChanged-=ParentVisibility;foreach(var item in items)if(item.Image!=null)item.Image.Dispose();items.Clear();}base.Dispose(disposing);}
}
}
