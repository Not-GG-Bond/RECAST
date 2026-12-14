using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PSAICanvas {
public sealed partial class FillBar {
    sealed partial class LayerStudioPage {
        // Separate pipe from SAM. Coalesce pointer changes while a label is pending.
        LocalSam helper;
        readonly SemaphoreSlim pipe=new SemaphoreSlim(1,1);
        int assistEpoch,localId;
        string localText="";
        bool HasAssist(string name){return File.Exists(Path.Combine(host.FilePath("sam-v1"),"objects-v1",name));}
        void StopAssist(){
            assistEpoch++;localId=0;localText="";
            var old=helper;helper=null;if(old!=null)Task.Run(()=>old.Close());
        }
        async Task<string> Assist(string line,int target){
            int epoch=assistEpoch;
            await pipe.WaitAsync();
            try{
                if(epoch!=assistEpoch || IsDisposed || (target!=0 && hot!=target))return null;
                if(helper==null){
                    var url=Json.Str(snapshot,"image");var dir=host.FilePath("sam-v1");
                    var h=helper=new LocalSam(dir,true);
                    if(await h.Query("I "+url.Substring(url.IndexOf(',')+1),20000)!="ready")throw new IOException();
                }
                if(epoch!=assistEpoch || (target!=0 && hot!=target))return null;
                string answer=await helper.Query(line,45000);
                return epoch==assistEpoch?answer:null;
            }catch{if(epoch==assistEpoch)StopAssist();return null;}
            finally{pipe.Release();}
        }
        async void LabelHover(int id,byte[] mask){
            if(nameHint.Length>0 || !HasAssist("names.npz"))return;
            await Task.Delay(55);
            if(IsDisposed || id!=hot || moving || stale || running)return;
            var value=await Assist("N "+Convert.ToBase64String(mask),id);
            if(IsDisposed || id!=hot || String.IsNullOrEmpty(value) || value=="-" || value=="error")return;
            try{localText=System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(value));localId=id;UpdateName();canvas.Invalidate();}catch(FormatException){}
        }
        Point? grip;int corner,moveVersion;
        RectangleF initial,dest;
        Bitmap cutout,backgroundPatch,castShadow;
        RectangleF shadowOffset;
        static Bitmap DecodeRepair(string encoded){
            using(var stream=new MemoryStream(Convert.FromBase64String(encoded)))
            using(var image=Image.FromStream(stream))return new Bitmap(image);
        }
        // Use exactly the same relative transform in the live overlay and the
        // committed PNG. The shadow never changes the object's hit area or grips.
        void PaintMovedObject(Graphics g,Rectangle r){
            if(castShadow!=null){
                var a=shadowOffset;
                var extent=Rectangle.Round(new RectangleF(r.X+r.Width*a.X,r.Y+r.Height*a.Y,r.Width*a.Width,r.Height*a.Height));
                if(extent.Width>0 && extent.Height>0)g.DrawImage(castShadow,extent);
            }
            if(cutout!=null)g.DrawImage(cutout,r);
        }
        bool moving,removing;
        Rectangle ImageRect(RectangleF bounds){
            var v=View();return Rectangle.Round(new RectangleF(v.X+v.Width*bounds.X,v.Y+v.Height*bounds.Y,v.Width*bounds.Width,v.Height*bounds.Height));
        }
        RectangleF SelectedRect(){return new RectangleF((float)selectedBounds.X/map.w,(float)selectedBounds.Y/map.h,(float)selectedBounds.Width/map.w,(float)selectedBounds.Height/map.h);}
        static Point Corner(Rectangle r,int i){return new Point((i&1)==0?r.Left:r.Right,(i&2)==0?r.Top:r.Bottom);}
        int GripAt(Point pt){
            if((tool!=Tool.None && !(canvas.Direct && tool==Tool.Edit)) || picked.Count==0 || running || sampleColor || stale || editResult!=null || sheetOpen || removing || files.Length!=0)return -1;
            var r=ImageRect(moving?dest:SelectedRect());
            for(int i=0;i<4;i++){var c=Corner(r,i);if(Math.Abs(c.X-pt.X)<=Px(7) && Math.Abs(c.Y-pt.Y)<=Px(7))return i;}
            if(!moving)return picked.Contains(At(pt))?4:-1;
            if(!r.Contains(pt) || cutout==null)return -1;
            int x=(int)((long)(pt.X-r.Left)*cutout.Width/r.Width),y=(int)((long)(pt.Y-r.Top)*cutout.Height/r.Height);
            return cutout.GetPixel(x,y).A>16?4:-1;
        }
        void DrawHandles(Graphics g){
            if(picked.Count==0 || (tool!=Tool.None && !(canvas.Direct && tool==Tool.Edit)) || sheetOpen || running || sampleColor || stale || editResult!=null || brushing || draggingBox || removing)return;
            var r=ImageRect(moving?dest:SelectedRect());
            var state=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;
            if(moving){
                if(backgroundPatch!=null)g.DrawImage(backgroundPatch,View());
                PaintMovedObject(g,r);
                using(var edge=new Pen(Color.FromArgb(195,255,255,255),1))g.DrawRectangle(edge,r);
            }
            int d=Px(4);for(int i=0;i<4;i++){
                var p=Corner(r,i);var circle=new Rectangle(p.X-d,p.Y-d,2*d,2*d);
                g.FillEllipse(Brushes.White,circle);g.DrawEllipse(Pens.DimGray,circle);
            }g.Restore(state);
        }
        void TrackGrip(Point pt){
            if(!grip.HasValue)return;
            int dx=pt.X-grip.Value.X,dy=pt.Y-grip.Value.Y;
            if(!moving && Math.Abs(dx)+Math.Abs(dy)<Px(4))return;
            if(!moving)BeginRepair(false);
            if(!moving)return;
            var v=View();float x=dx/(float)Math.Max(1,v.Width),y=dy/(float)Math.Max(1,v.Height);
            var r=initial;
            if(corner==4){r.X=Math.Max(0,Math.Min(1-r.Width,r.X+x));r.Y=Math.Max(0,Math.Min(1-r.Height,r.Y+y));}
            else{
                bool left=(corner&1)==0,top=(corner&2)==0;
                float w=r.Width*v.Width,h=r.Height*v.Height;
                float factor=1+((left?-dx:dx)*w+(top?-dy:dy)*h)/Math.Max(1,w*w+h*h);
                float max=Math.Min((left?r.Right:1-r.Left)/r.Width,(top?r.Bottom:1-r.Top)/r.Height);
                factor=Math.Min(max,Math.Max(.1f,factor));
                if(left)r.X+=r.Width*(1-factor);if(top)r.Y+=r.Height*(1-factor);
                r.Width*=factor;r.Height*=factor;
            }
            dest=r;skipClick=true;PositionQuick();canvas.Invalidate();
        }
        void CancelMove(){
            moveVersion++;nextObject=null;grip=null;moving=removing=false;
            if(cutout!=null)cutout.Dispose();cutout=null;
            if(backgroundPatch!=null)backgroundPatch.Dispose();backgroundPatch=null;
            if(castShadow!=null)castShadow.Dispose();castShadow=null;shadowOffset=RectangleF.Empty;
            canvas.Cursor=Cursors.Default;
        }
        async void BeginRepair(bool remove){
            if(moving || picked.Count==0 || running || stale)return;
            if(!HasAssist("lama.onnx")){
                if(remove)SubmitEdit(true);else{grip=null;skipClick=true;info.Text="未安装本地补背景模型";}return;
            }
            int version=++moveVersion;
            try{
                CancelAim();Highlight(0);skipClick=true;tool=Tool.None;sampleColor=false;
                moving=true;removing=remove;dest=SelectedRect();
                if(!remove){
                    using(var patch=map.Mask(picked,0,source)){
                        var rect=ToPixels(dest);cutout=patch.Clone(rect,PixelFormat.Format32bppArgb);
                    }
                }
                info.Text="正在本地补全背景…";Sync();
                string query=(remove?"R ":"M ")+map.Packed(picked);
                // A previous edit may cover the surface needed for lighting measurements.
                if(draftInk!=null && !String.IsNullOrEmpty(originalUrl)){
                    var occupied=new byte[(map.w*map.h+7)/8];
                    foreach(var step in edits)if(step.occupied!=null)
                        for(int k=0;k<occupied.Length;k++)occupied[k]|=step.occupied[k];
                    var region=selectedBounds;region.Inflate(22,110);
                    region.Intersect(new Rectangle(0,0,map.w,map.h));
                    bool nearby=false;
                    for(int y=region.Top;y<region.Bottom && !nearby;y++)
                        for(int x=region.Left;x<region.Right;x++){
                            int k=y*map.w+x;if((occupied[k>>3]&(1<<(k&7)))!=0){nearby=true;break;}
                        }
                    if(nearby)query+=" "+Convert.ToBase64String(occupied)+" "+originalUrl.Substring(originalUrl.IndexOf(',')+1);
                }
                string result=await Assist(query,0);
                if(IsDisposed || version!=moveVersion)return;
                if(String.IsNullOrEmpty(result) || result=="error")throw new IOException();
                var parts=result.Split(' ');
                backgroundPatch=DecodeRepair(parts[0]);
                if(backgroundPatch.Size!=source.Size)throw new IOException();
                if(!remove && parts.Length==4){
                    int x,y;
                    if(!Int32.TryParse(parts[1],out x) || !Int32.TryParse(parts[2],out y))throw new IOException();
                    castShadow=DecodeRepair(parts[3]);
                    if(x<0 || y<0 || x>source.Width-castShadow.Width || y>source.Height-castShadow.Height)throw new IOException();
                    var basis=ToPixels(SelectedRect());
                    shadowOffset=new RectangleF((x-basis.X)/(float)basis.Width,(y-basis.Y)/(float)basis.Height,
                        castShadow.Width/(float)basis.Width,castShadow.Height/(float)basis.Height);
                }else if(parts.Length!=1)throw new IOException();
                if(remove){var patch=backgroundPatch;backgroundPatch=null;CancelMove();PreviewPatch(patch);info.Text="本地移除预览 · 原图保留";}
                else if(nextObject.HasValue)KeepEdit();
                else{info.Text="拖动调整 · 点下一个物体继续";Sync();}
            }catch{if(!IsDisposed && version==moveVersion){CancelMove();Sync();info.Text="本地补背景失败 · 原图未修改";}}
        }
        Rectangle ToPixels(RectangleF r){
            int x=Math.Max(0,Math.Min(source.Width-1,(int)Math.Round(r.X*source.Width)));
            int y=Math.Max(0,Math.Min(source.Height-1,(int)Math.Round(r.Y*source.Height)));
            return Rectangle.FromLTRB(x,y,Math.Min(source.Width,Math.Max(x+1,(int)Math.Round(r.Right*source.Width))),Math.Min(source.Height,Math.Max(y+1,(int)Math.Round(r.Bottom*source.Height))));
        }
        Bitmap movedBase;
        void ConfirmMove(){
            if(!moving || removing || backgroundPatch==null || cutout==null)return;
            var patch=new Bitmap(source.Width,source.Height);
            using(var g=Graphics.FromImage(patch)){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                PaintMovedObject(g,ToPixels(dest));
            }
            movedBase=backgroundPatch;backgroundPatch=null;CancelMove();PreviewPatch(patch);info.Text="预览 · 背景与物体分两层回填";
        }
    }
}
}
