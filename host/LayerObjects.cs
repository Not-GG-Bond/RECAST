using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PSAICanvas {
internal static class ObjectEdit {
    // Keep the original coverage, including partial alpha. Only the resulting
    // patch goes back to Photoshop, so unselected pixels stay untouched.
    internal static void Paint(Bitmap patch,Color target,Bitmap generated=null,bool inverse=false){
        var area=new Rectangle(Point.Empty,patch.Size);
        var bits=patch.LockBits(area,ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
        BitmapData other=null;
        try{
            if(generated!=null)other=generated.LockBits(area,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            var row=new int[area.Width];var edit=new int[row.Length];
            double light=(target.R*.2126+target.G*.7152+target.B*.0722)/255;
            for(int y=0;y<area.Height;y++){
                var ptr=IntPtr.Add(bits.Scan0,y*bits.Stride);Marshal.Copy(ptr,row,0,row.Length);
                if(other!=null)Marshal.Copy(IntPtr.Add(other.Scan0,y*other.Stride),edit,0,row.Length);
                for(int x=0;x<row.Length;x++){
                    int p=row[x],alpha=p&unchecked((int)0xff000000);
                    if(inverse){row[x]=~alpha;continue;}
                    if(alpha==0)continue;
                    if(other!=null){row[x]=alpha|(edit[x]&0xffffff);continue;}
                    double lum=((p>>16&255)*.2126+(p>>8&255)*.7152+(p&255)*.0722)/255;
                    double scale=lum<light?lum/Math.Max(.0001,light):(1-lum)/Math.Max(.0001,1-light);
                    double add=lum<light?0:255*(1-scale);
                    row[x]=alpha|((int)Math.Round(target.R*scale+add)<<16)|((int)Math.Round(target.G*scale+add)<<8)|(int)Math.Round(target.B*scale+add);
                }
                Marshal.Copy(row,0,ptr,row.Length);
            }
        }finally{if(other!=null)generated.UnlockBits(other);patch.UnlockBits(bits);}
    }
    internal static string MaskUrl(Bitmap patch){
        using(var mask=(Bitmap)patch.Clone())using(var stream=new MemoryStream()){
            Paint(mask,Color.Empty,null,true);mask.Save(stream,ImageFormat.Png);return ApiClient.DataUrl(stream.ToArray());
        }
    }
    internal static void ApplyOutput(Bitmap patch,string url){
        using(var stream=new MemoryStream(ApiClient.ReferenceBytes(url)))using(var returned=Image.FromStream(stream)){
            if(Math.Abs((double)returned.Width*patch.Height/returned.Height/patch.Width-1)>.015)throw new Exception("返回画幅有偏差，已停止合成以免错位。");
            using(var scaled=new Bitmap(patch.Width,patch.Height,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(scaled))using(var opt=new ImageAttributes()){
                    g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    opt.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
                    g.DrawImage(returned,new Rectangle(0,0,patch.Width,patch.Height),0,0,returned.Width,returned.Height,GraphicsUnit.Pixel,opt);
                }
                Paint(patch,Color.Empty,scaled);
            }
        }
    }
}
public sealed partial class FillBar {
    sealed partial class LayerStudioPage {
        Point? boxOrigin;bool draggingBox,sampleColor,editing;
        Rectangle dragRect;
        string boxPrompt,referenceUrl;
        Bitmap editResult,editPreview;
        TextBox instruction,hex;
        Button attach,submit,placeEdit,discard,eyedrop,previewColor;
        void MoveBox(Point point){
            Point start=boxOrigin.Value;
            var rect=Rectangle.Intersect(View(),Rectangle.FromLTRB(Math.Min(start.X,point.X),Math.Min(start.Y,point.Y),Math.Max(start.X,point.X),Math.Max(start.Y,point.Y)));
            if(!draggingBox && (rect.Width<6 || rect.Height<6))return;
            if(!draggingBox){CancelAim();Highlight(0);draggingBox=skipClick=true;}
            dragRect=rect;canvas.Invalidate();
        }
        void FinishBox(Point point){
            MoveBox(point);var r=View();var b=dragRect;draggingBox=false;canvas.Invalidate();
            if(b.Width<6 || b.Height<6 || sam==null || running)return;
            CancelAim();aim=new Point(b.X+b.Width/2,b.Y+b.Height/2);
            boxPrompt=String.Format(CultureInfo.InvariantCulture," {0} {1} {2} {3}",(b.Left-r.X)/(double)r.Width,(b.Top-r.Y)/(double)r.Height,(b.Right-r.X)/(double)r.Width,(b.Bottom-r.Y)/(double)r.Height);
            clickAdd=(ModifierKeys&Keys.Shift)!=0;pending=clickWaiting=true;Pump();
        }
        void SetExtent(bool expand){
            wider=expand;extent.Text=wider?"允许扩边":"仅原轮廓";
            ((CanvasButton)extent).Active=wider;extent.Invalidate();PositionQuick();canvas.Invalidate();
        }
        RectangleF ExpandedArea(){
            var r=SelectedRect();r.Inflate(.29f*r.Width,.105f*r.Height);
            return RectangleF.Intersect(r,new RectangleF(0,0,1,1));
        }
        Bitmap EditMask(bool expand){
            if(!expand)return map.Mask(picked,0,source);
            var patch=new Bitmap(source.Width,source.Height);
            using(var g=Graphics.FromImage(patch))g.FillRectangle(Brushes.White,ToPixels(ExpandedArea()));
            return patch;
        }
        void DrawObjectHints(Graphics g){
            if(wider && editor.Visible && picked.Count>0 && !running)
                using(var pen=new Pen(Color.White,1.5f){DashStyle=System.Drawing.Drawing2D.DashStyle.Dash})g.DrawRectangle(pen,ImageRect(ExpandedArea()));
            if(draggingBox)using(var pen=new Pen(Color.LightSkyBlue,2))if(!dragRect.IsEmpty)g.DrawRectangle(pen,dragRect);
            DrawName(g);
        }
        void SampleAt(Point point){
            var r=View();if(!r.Contains(point))return;
            var color=source.GetPixel((int)((long)(point.X-r.X)*source.Width/r.Width),(int)((long)(point.Y-r.Y)*source.Height/r.Height));
            hex.Text="#"+(color.ToArgb()&0xffffff).ToString("X6");sampleColor=false;canvas.Cursor=Cursors.Default;canvas.Invalidate();info.Text="已取色 "+hex.Text;
        }
        void DropPreview(){
            if(movedBase!=null){movedBase.Dispose();movedBase=null;}
            if(editPreview!=null){canvas.Image=source;editPreview.Dispose();editPreview=null;}
            if(editResult!=null){editResult.Dispose();editResult=null;}
            canvas.Invalidate();
        }
        void ResetObjectTools(){
            CancelMove();DropPreview();objects.Clear();boxOrigin=null;referenceUrl=null;
            tool=Tool.None;sampleColor=false;draggingBox=false;
            if(instruction!=null){instruction.Clear();ClearReference();}
        }
        void PreviewPatch(Bitmap patch){
            tool=Tool.None;CancelAim();Highlight(0);editPreview=(Bitmap)source.Clone();
            using(var g=Graphics.FromImage(editPreview)){if(movedBase!=null)g.DrawImageUnscaled(movedBase,0,0);g.DrawImageUnscaled(patch,0,0);}
            editResult=patch;canvas.Image=editPreview;info.Text="预览 · 仅回填选区，保留原图";Sync();
        }
        void Recolor(){
            int rgb;var value=hex.Text.Trim().TrimStart('#');
            if(value.Length!=6 || !int.TryParse(value,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out rgb)){info.Text="请填写六位色值，如 #008B91";return;}
            var patch=map.Mask(picked,0,source);
            try{ObjectEdit.Paint(patch,Color.FromArgb(rgb));PreviewPatch(patch);}catch(Exception ex){patch.Dispose();info.Text=ex.Message;}
        }
        void PlaceObject(object sender,EventArgs args){
            if(editResult!=null)CommitDraft(false);
        }
        async void SubmitEdit(bool remove=false){
            if(running){if(editing)ownJob.Cancel();return;}
            string text=instruction.Text.Trim(),reference=referenceUrl;
            if(remove){reference=null;text="移除选中的物体，补全被它遮挡的背景、纹理和光影。";}
            if(text.Length==0 && reference!=null)text="用第二张参考图中的产品替换选中对象，保留原有光影。";
            if(text.Length==0){info.Text="请输入修改要求或添加参考图";instruction.Focus();return;}
            Bitmap patch=null;
            try{
                var cfg=BeginObjectJob(false);if(cfg==null)return;
                var token=ownJob.Token;var key=host.apiKey;string image=Json.Str(snapshot,"image");
                patch=EditMask(wider && !remove);
                if(wider && !remove)text+="\n只修改画面中选定的主体，允许新造型超出原物体轮廓。保留相邻物体、前景遮挡、文字和环境，匹配原透视、材质与光影。";
                var images=reference==null?new[]{image}:new[]{image,reference};
                var result=await Task.Run(()=>host.api.Generate(cfg,key,text,images,"",token,ObjectEdit.MaskUrl(patch)),token);
                token.ThrowIfCancellationRequested();if(IsDisposed)return;
                await Task.Run(()=>ObjectEdit.ApplyOutput(patch,result[0]),token);
                token.ThrowIfCancellationRequested();if(IsDisposed)return;
                PreviewPatch(patch);patch=null;
            }catch(Exception ex){if(!IsDisposed)info.Text=ex is OperationCanceledException?"编辑已停止，未自动重发":ex.Message;}
            finally{if(patch!=null)patch.Dispose();if(editing)EndObjectJob();}
        }
    }
}
}
