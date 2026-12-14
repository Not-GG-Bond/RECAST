using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PSAICanvas {
public sealed partial class FillBar {
    sealed partial class LayerStudioPage {
        // Each edit stores full-canvas transparent PNGs in paint order. Only
        // the working composite and its overlay need decoded pixel buffers.
        sealed class DraftStep {
            internal byte[] repair,subject,occupied;
            internal void Paint(Graphics g){
                foreach(var data in new[]{repair,subject})if(data!=null)
                    using(var stream=new MemoryStream(data))using(var image=Image.FromStream(stream))g.DrawImageUnscaled(image,0,0);
            }
        }
        readonly List<DraftStep> edits=new List<DraftStep>();
        Bitmap draftInk;
        string originalUrl;
        PointF? nextObject;
        Button keepEdit,undoEdit,commitEdits;
        bool HasDraft { get {return edits.Count>0 || moving || editResult!=null;} }
        static byte[] PngBytes(Bitmap image){
            if(image==null)return null;
            using(var buffer=new MemoryStream()){image.Save(buffer,ImageFormat.Png);return buffer.ToArray();}
        }
        void ClearDraft(){
            edits.Clear();originalUrl=null;nextObject=null;
            if(draftInk!=null)draftInk.Dispose();draftInk=null;
        }
        void ChangeWorkingImage(Bitmap image,Bitmap ink,string url){
            var old=source;var previous=draftInk;
            source=image;draftInk=ink;snapshot["image"]=url;canvas.Image=image;
            ClearHover();old.Dispose();if(previous!=null)previous.Dispose();
            map=new HoverMap(source.Size);dirty=true;Sync();StartSam();
        }
        // The next click is recorded in document space while LaMa finishes.
        void ContinueAt(Point point){
            var v=View();if(!v.Contains(point) || removing || stale || running)return;
            nextObject=new PointF((point.X-v.Left)/(float)v.Width,(point.Y-v.Top)/(float)v.Height);
            if(moving && backgroundPatch==null){info.Text="正在补全背景，随后选中下一个物体…";return;}
            KeepEdit();
        }
        void KeepEdit(){
            if(stale || running || removing)return;
            var next=nextObject;
            if(moving)ConfirmMove();
            if(editResult==null || editPreview==null)return;
            Bitmap ink=null;
            try{
                var step=new DraftStep{repair=PngBytes(movedBase),subject=PngBytes(editResult)};
                // Record the protected subject, excluding its old background repair.
                var coverage=new HoverMap(source.Size);
                coverage.AddForeground(editResult,1);
                step.occupied=Convert.FromBase64String(coverage.Packed(new HashSet<int>{1}));
                var url=ApiClient.DataUrl(PngBytes(editPreview));
                ink=draftInk==null?new Bitmap(source.Width,source.Height):(Bitmap)draftInk.Clone();
                using(var g=Graphics.FromImage(ink)){
                    if(movedBase!=null)g.DrawImageUnscaled(movedBase,0,0);
                    g.DrawImageUnscaled(editResult,0,0);
                }
                if(edits.Count==0)originalUrl=Json.Str(snapshot,"image");
                edits.Add(step);
                nextObject=null;
                var image=editPreview;editPreview=null;var overlayImage=ink;ink=null;
                ChangeWorkingImage(image,overlayImage,url);
                info.Text="已暂存 "+edits.Count+" 步 · 继续选取物体";
                if(next.HasValue){var v=View();Aim(new Point(v.Left+(int)Math.Round(next.Value.X*v.Width),v.Top+(int)Math.Round(next.Value.Y*v.Height)),false,false,true,false);}
            }catch(Exception ex){nextObject=null;info.Text="暂存失败 · "+ex.Message;}
            finally{if(ink!=null)ink.Dispose();}
        }
        void UndoEdit(){
            if(stale || running || moving || editResult!=null || edits.Count==0)return;
            Bitmap image=null,ink=null;
            try{
                using(var stream=new MemoryStream(Convert.FromBase64String(originalUrl.Substring(originalUrl.IndexOf(',')+1))))
                using(var baseImage=Image.FromStream(stream))image=new Bitmap(baseImage);
                var url=originalUrl;
                if(edits.Count>1){
                    ink=new Bitmap(image.Width,image.Height);
                    using(var g=Graphics.FromImage(ink))using(var target=Graphics.FromImage(image)){
                        for(int i=0;i<edits.Count-1;i++){edits[i].Paint(g);edits[i].Paint(target);}
                    }
                    url=ApiClient.DataUrl(PngBytes(image));
                }
                edits.RemoveAt(edits.Count-1);if(edits.Count==0)originalUrl=null;
                var fresh=image;var overlayImage=ink;image=ink=null;
                ChangeWorkingImage(fresh,overlayImage,url);info.Text="已撤销上一步 · 剩余 "+edits.Count+" 步";
            }catch(Exception ex){info.Text="撤销失败 · "+ex.Message;}
            finally{if(image!=null)image.Dispose();if(ink!=null)ink.Dispose();}
        }
        // One guarded import for the entire sequence, even when the last
        // operation extracts an object rather than editing it.
        void CommitDraft(bool extract){
            if(stale || running || moving || snapshot==null || host.placing || (!extract && !HasDraft))return;
            string dir=null;bool placing=false;var paths=new List<string>();
            try{
                Ready();VerifyTarget();placing=host.placing=true;host.UpdateBridgeActivity();
                dir=Directory.CreateDirectory(Path.Combine(host.FilePath("temp"),"edits-"+Guid.NewGuid().ToString("N"))).FullName;
                Action<string,int,byte[]> add=(kind,n,bytes)=>{
                    if(bytes==null)return;
                    string path=Path.Combine(dir,kind+"-"+n+".png");paths.Add(path);File.WriteAllBytes(path,bytes);
                };
                WriteDraftLayers(add);
                if(extract)using(var im=map.Mask(picked,0,source))add("extract",edits.Count+1,PngBytes(im));
                FillCapture.ImportLayers((Map)snapshot["meta"],paths.ToArray());
                FinishImport(extract?"已提取到新图层":"已回填 "+paths.Count+" 个图层");
            }catch(Exception ex){info.Text=ex.Message;}
            finally{
                if(placing){host.placing=false;host.UpdateBridgeActivity();}
                try{foreach(var path in paths)File.Delete(path);if(dir!=null)Directory.Delete(dir);}
                catch(IOException){}catch(UnauthorizedAccessException){}
                Sync();
            }
        }
        void WriteDraftLayers(Action<string,int,byte[]> add){
            int n=0;
            foreach(var step in edits){n++;add("repair",n,step.repair);add("edit",n,step.subject);}
            if(editResult!=null){n++;add("repair",n,PngBytes(movedBase));add("edit",n,PngBytes(editResult));}
        }
    }
}
}
