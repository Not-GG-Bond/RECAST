using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.IO;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace PSAICanvas {
internal sealed class HoverMap {
    public readonly int w,h;
    readonly int[] labels;
    static int[] Pixels(Bitmap b){
        var p=new int[b.Width*b.Height];var data=b.LockBits(new Rectangle(Point.Empty,b.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{for(int y=0;y<b.Height;y++)Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),p,y*b.Width,b.Width);}finally{b.UnlockBits(data);}return p;
    }
    public HoverMap(Size source){
        double s=1024.0/Math.Max(source.Width,source.Height);
        w=Math.Max(1,(int)Math.Round(source.Width*s));h=Math.Max(1,(int)Math.Round(source.Height*s));labels=new int[w*h];
    }
    public void AddForeground(Bitmap image,int id){
        using(var b=new Bitmap(image,w,h)){
            var p=Pixels(b);for(int k=0;k<p.Length;k++)if((uint)p[k]>>24>=96)labels[k]=id;
        }
    }
    public void Candidate(byte[] bits,HashSet<int> keep,int id){
        if(bits.Length!=(labels.Length+7)/8)throw new InvalidDataException("识别区域尺寸异常");
        for(int i=0;i<labels.Length;i++)if(labels[i]==0 || !keep.Contains(labels[i]))
            labels[i]=(bits[i>>3]&(1<<(i&7)))!=0?id:0;
    }
    public void Prune(HashSet<int> keep){
        for(int i=0;i<labels.Length;i++)if(!keep.Contains(labels[i]))labels[i]=0;
    }
    public bool Near(int x,int y,int id){
        for(int j=Math.Max(0,y-5);j<=Math.Min(h-1,y+5);j++)
            for(int i=Math.Max(0,x-5);i<=Math.Min(w-1,x+5);i++)
                if((x-i)*(x-i)+(y-j)*(y-j)<=25 && labels[j*w+i]==id)return true;
        return false;
    }
    public string Packed(HashSet<int> selected){
        var bytes=new byte[(labels.Length+7)/8];
        for(int i=0;i<labels.Length;i++)if(labels[i]!=0 && selected.Contains(labels[i]))bytes[i>>3]|=(byte)(1<<(i&7));
        return Convert.ToBase64String(bytes);
    }
    public int[] Snapshot(){return (int[])labels.Clone();}
    public bool HasLabel(int id){return Array.IndexOf(labels,id)>=0;}
    public Rectangle BoundsOf(HashSet<int> ids){
        int l=w,t=h,r=-1,b=-1;
        for(int i=0;i<labels.Length;i++)if(labels[i]!=0 && ids.Contains(labels[i])){
            int x=i%w,y=i/w;l=Math.Min(l,x);r=Math.Max(r,x);t=Math.Min(t,y);b=Math.Max(b,y);
        }
        return r<0?Rectangle.Empty:Rectangle.FromLTRB(l,t,r+1,b+1);
    }
    public void Restore(int[] saved){Array.Copy(saved,labels,labels.Length);}
    public void PaintSegment(Point start,Point end,int radius,int id){
        int dx=end.X-start.X,dy=end.Y-start.Y;
        int steps=Math.Max(1,Math.Max(Math.Abs(dx),Math.Abs(dy)));
        for(int n=0;n<=steps;n++){
            int cx=start.X+dx*n/steps,cy=start.Y+dy*n/steps;
            for(int y=Math.Max(0,cy-radius);y<=Math.Min(h-1,cy+radius);y++){
                int extent=(int)Math.Sqrt(radius*radius-(y-cy)*(y-cy));
                int last=y*w+Math.Min(w-1,cx+extent);
                for(int k=y*w+Math.Max(0,cx-extent);k<=last;k++)if(id==0 || labels[k]==0)labels[k]=id;
            }
        }
    }
    public void Recount(HashSet<int> selected){selected.Clear();int previous=0;foreach(int id in labels){if(id>0 && id!=previous)selected.Add(id);previous=id;}}
    public int Hit(int x,int y){return x<0||y<0||x>=w||y>=h?0:Math.Max(0,labels[y*w+x]);}
    // Pixel-centred interpolation. Clamp at the canvas edges so a product touching
    // the frame stays opaque there. Only alpha changes, never the source colours.
    static int[] Axis(int size,int grid){
        var positions=new int[size];
        for(int i=0;i<size;i++)positions[i]=(int)Math.Max(0,Math.Min((grid-1)*256L,((2L*i+1)*grid*128+size/2)/size-128));
        return positions;
    }
    Bitmap ExtractMask(HashSet<int> selected,Bitmap source){
        var covered=new byte[labels.Length];
        for(int i=0;i<labels.Length;i++)if(labels[i]!=0 && selected.Contains(labels[i]))covered[i]=1;
        var b=source.Clone(new Rectangle(Point.Empty,source.Size),PixelFormat.Format32bppArgb);
        try{
            int width=b.Width,height=b.Height;
            var xs=Axis(width,w);var ys=Axis(height,h);var row=new int[width];
            var bits=b.LockBits(new Rectangle(Point.Empty,b.Size),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
            try{for(int y=0;y<height;y++){
                int top=(ys[y]>>8)*w,bottom=Math.Min(top+w,covered.Length-w),v=ys[y]&255;
                var ptr=IntPtr.Add(bits.Scan0,y*bits.Stride);Marshal.Copy(ptr,row,0,width);
                for(int x=0;x<width;x++){
                    int left=xs[x]>>8,right=Math.Min(left+1,w-1),u=xs[x]&255;
                    int a=covered[top+left]*(256-u)+covered[top+right]*u;
                    int c=covered[bottom+left]*(256-u)+covered[bottom+right]*u;
                    int coverage=a*(256-v)+c*v;
                    if(coverage==65536)continue;
                    int alpha=((int)((uint)row[x]>>24)*coverage+32768)>>16;
                    row[x]=alpha==0?0:(row[x]&0xffffff)|(alpha<<24);
                }
                Marshal.Copy(row,0,ptr,width);
            }}finally{b.UnlockBits(bits);}return b;
        }catch{b.Dispose();throw;}
    }
    public Bitmap Mask(HashSet<int> selected,int hot,Bitmap source){
        if(source!=null)return ExtractMask(selected,source);
        var b=new Bitmap(w,h);var row=new int[w];
        try{
            var bits=b.LockBits(new Rectangle(Point.Empty,b.Size),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try{for(int y=0;y<h;y++){
                var ptr=IntPtr.Add(bits.Scan0,y*bits.Stride);
                for(int x=0;x<w;x++){
                    int at=y*w+x;
                    int id=labels[at];bool pick=id>0 && selected.Count>0 && selected.Contains(id);
                    row[x]=0;if(id<=0 || (!pick && id!=hot))continue;
                    bool edge=x==0||y==0||x==w-1||y==h-1||labels[at-1]!=id||labels[at+1]!=id||labels[at-w]!=id||labels[at+w]!=id;
                    row[x]=edge?unchecked((int)0xbfffffff):pick?0x4dffffff:0x29ffffff;
                }
                Marshal.Copy(row,0,ptr,row.Length);
            }}finally{b.UnlockBits(bits);}return b;
        }catch{b.Dispose();throw;}
    }
}
public sealed partial class FillBar {
    sealed partial class LayerStudioPage {
        HoverMap map;Bitmap overlay;int hot;
        readonly HashSet<int> picked=new HashSet<int>();
        Rectangle View(){
            if(canvas.Direct)return document;
            var im=canvas.Image;if(im==null)return Rectangle.Empty;
            double s=Math.Min((double)canvas.ClientSize.Width/im.Width,(double)canvas.ClientSize.Height/im.Height);
            int w=(int)(im.Width*s),h=(int)(im.Height*s);return new Rectangle((canvas.Width-w)/2,(canvas.Height-h)/2,w,h);
        }
        int At(Point p){var r=View();return map==null||!r.Contains(p)?0:map.Hit((p.X-r.X)*map.w/r.Width,(p.Y-r.Y)*map.h/r.Height);}
        int[] undoLabels;
        bool brushing,skipClick;
        int brushId;
        Point lastBrush;
        void ClearHover(){StopSam();ResetObjectTools();map=null;hot=0;picked.Clear();undoLabels=null;brushing=skipClick=false;if(overlay!=null)overlay.Dispose();overlay=null;}
        void RememberSelection(){
            CancelAim();map.Prune(picked);undoLabels=map.Snapshot();
        }
        void UndoSelection(){
            if(undoLabels==null || running || brushing || files.Length!=0)return;
            CancelAim();map.Restore(undoLabels);undoLabels=null;map.Recount(picked);
            Highlight(0,true);Sync();info.Text="已撤销上一步选区修改";
        }
        void BeginBrush(Point point,bool erase){
            if(running || map==null || files.Length!=0 || !View().Contains(point))return;
            RememberSelection();brushing=skipClick=true;brushId=erase?0:++candidate;
            if(!erase)picked.Add(brushId);
            lastBrush=point;BrushTo(point);
        }
        void BrushTo(Point point){
            var r=View();if(!brushing || r.Width<1 || r.Height<1)return;
            point.X=Math.Max(r.Left,Math.Min(r.Right-1,point.X));point.Y=Math.Max(r.Top,Math.Min(r.Bottom-1,point.Y));
            Func<Point,Point> grid=p=>new Point((p.X-r.Left)*map.w/r.Width,(p.Y-r.Top)*map.h/r.Height);
            map.PaintSegment(grid(lastBrush),grid(point),Math.Max(1,(int)Math.Round(4.0*DeviceDpi/96*map.w/r.Width)),brushId);
            lastBrush=point;Highlight(0,true);
        }
        void EndBrush(){
            if(!brushing)return;brushing=false;map.Recount(picked);Sync();
            info.Text="已修正选区 · Ctrl + Z 撤销上一步";
        }
        void Highlight(int id,bool force=false){
            if(!force && hot==id)return;hot=id;
            if(overlay!=null)overlay.Dispose();overlay=null;
            if(map!=null && (id>0||picked.Count>0))overlay=map.Mask(picked,id,null);
            if(id>0 && canvas.Direct)fade.Restart();
            hotBounds=map!=null && id>0?map.BoundsOf(new HashSet<int>{id}):Rectangle.Empty;
            UpdateName();
            if(!sampleColor)canvas.Cursor=id>0?Cursors.Hand:Cursors.Default;
            canvas.Invalidate();
        }
        void Pick(int id,bool add){
            tool=Tool.None;sampleColor=false;CancelAim();
            undoLabels=map.Snapshot();
            for(int i=0;i<undoLabels.Length;i++)if(undoLabels[i]!=0 && !picked.Contains(undoLabels[i]))undoLabels[i]=0;
            if(!picked.Remove(id)){if(!add)picked.Clear();picked.Add(id);}
            if(canvas.Direct && picked.Count>0){
                tool=Tool.Edit;
                subjectTitle.Text=picked.Count>1?"已选 "+picked.Count+" 个区域":hot==id && picked.Contains(id) && nameHint.Length>0?nameHint:"所选物体";
            }
            map.Prune(picked);Highlight(0,true);Sync();info.Text=picked.Count==0?"移动鼠标选取物体":picked.Count==1?"拖动物体 · 拉角缩放":"已选 "+picked.Count+" 个区域";
        }
        void ClearSelection(){
            if(running || map==null || files.Length!=0)return;
            RememberSelection();picked.Clear();map.Prune(picked);Highlight(0,true);Sync();info.Text="已清空选区 · Ctrl + Z 撤销";
        }
        void BindHover(){
            canvas.Paint+=delegate(object sender,PaintEventArgs e){DrawInteraction(e.Graphics);};
            canvas.MouseDown+=delegate(object sender,MouseEventArgs e){
                skipClick=false;
                if(running || stale)return;
                if(editResult!=null){
                    if(e.Button==MouseButtons.Left && ModifierKeys==Keys.None)ContinueAt(e.Location);
                    skipClick=true;return;
                }
                if(sheetOpen && files.Length==0){sheetOpen=false;Sync();}
                if(e.Button==MouseButtons.Left && ModifierKeys==Keys.None && (corner=GripAt(e.Location))>=0){
                    grip=e.Location;initial=moving?dest:SelectedRect();boxOrigin=null;ActiveControl=null;return;
                }
                if(moving){
                    if(e.Button==MouseButtons.Left && ModifierKeys==Keys.None)ContinueAt(e.Location);
                    skipClick=true;return;
                }
                if(!View().Contains(e.Location) && e.Button==MouseButtons.Left){
                    if(tool!=Tool.None)SetTool(Tool.None);else if(picked.Count>0)ClearSelection();
                    skipClick=true;return;
                }
                if(sampleColor && e.Button==MouseButtons.Left){SampleAt(e.Location);skipClick=true;return;}
                if(e.Button==MouseButtons.Left && files.Length==0 && View().Contains(e.Location))boxOrigin=e.Location;
                else boxOrigin=null;
                if(e.Button==MouseButtons.Left)ActiveControl=null;
                if(e.Button==MouseButtons.Left && files.Length==0 && (ModifierKeys&(Keys.Control|Keys.Alt))!=0){
                    BeginBrush(e.Location,(ModifierKeys&Keys.Alt)!=0);
                }
            };
            canvas.MouseUp+=delegate(object sender,MouseEventArgs e){if(grip.HasValue){TrackGrip(e.Location);grip=null;}if(draggingBox)FinishBox(e.Location);boxOrigin=null;EndBrush();};
            canvas.MouseCaptureChanged+=delegate{if(!canvas.Capture){grip=null;EndBrush();boxOrigin=null;draggingBox=false;canvas.Invalidate();}};
            canvas.MouseMove+=delegate(object sender,MouseEventArgs e){
                if(running || editResult!=null || sampleColor || stale)return;
                if(grip.HasValue && e.Button==MouseButtons.Left){TrackGrip(e.Location);return;}
                int handle=GripAt(e.Location);
                if(handle>=0 && ModifierKeys==Keys.None){CancelAim();Highlight(0);canvas.Cursor=handle==4?Cursors.SizeAll:handle==0 || handle==3?Cursors.SizeNWSE:Cursors.SizeNESW;return;}
                if(moving){canvas.Cursor=Cursors.Default;return;}
                if(hot==0)canvas.Cursor=Cursors.Default;
                if(brushing)BrushTo(e.Location);
                else if(boxOrigin.HasValue && e.Button==MouseButtons.Left)MoveBox(e.Location);
                else if(files.Length==0)Aim(e.Location,false);else Highlight(At(e.Location));
            };
            canvas.MouseLeave+=delegate{if(!clickWaiting && !draggingBox)CancelAim();Highlight(0);};
            canvas.MouseClick+=delegate(object sender,MouseEventArgs e){
                if(moving || skipClick || brushing || editResult!=null || stale)return;
                if(!running && files.Length==0 && e.Button==MouseButtons.Right){Aim(e.Location,true,(ModifierKeys&Keys.Alt)!=0);return;}
                if(running || e.Button!=MouseButtons.Left)return;
                int id=At(e.Location);if(id==0 && hot>0 && e.Location==aim)id=hot;
                bool add=(ModifierKeys&Keys.Shift)!=0;
                if(files.Length==0 && (id==0 || (hot!=id && !picked.Contains(id)))){Aim(e.Location,false,false,true,add);return;}
                if(id==0)return;
                if(files.Length>0){
                    int index=files.Length-1-id;bool only=layers.CheckedItems.Count==1 && layers.GetItemChecked(index);
                    updating=true;
                    if(add)layers.SetItemChecked(index,!layers.GetItemChecked(index));
                    else for(int i=0;i<files.Length;i++)layers.SetItemChecked(i,!only && i==index);
                    updating=false;Render();ShowImage(true);
                }else{
                    Pick(id,add);
                }
            };
        }
        void Extract(object sender,EventArgs args){
            if(running || map==null || picked.Count==0 || files.Length!=0)return;
            CommitDraft(true);
        }
    }
}
}
