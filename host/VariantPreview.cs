using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace PSAICanvas {
// Preview files are local, bounded snapshots. Refreshing a gallery never asks PS
// to render, opens a document, or saves a full composite for each variation.
public static class VariantPreview {
    const long MaximumBytes=80L*1024*1024,MaximumPixels=64000000;
    const int Width=320,Height=200;
    const double MaximumCoordinate=1000000;
    const string PreviewDirectory=".recast-previews";
    static readonly Color FrameColor=Color.FromArgb(37,37,42),CheckerColor=Color.FromArgb(64,64,70);
    static bool SafeName(string value) {
        return !string.IsNullOrWhiteSpace(value) && value.Length<=220 && value!="." && value!=".." && value==value.Trim() && !value.EndsWith(".",StringComparison.Ordinal) &&
            value.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !Path.IsPathRooted(value) && Path.GetFileName(value)==value;
    }
    static bool Reparse(string path) { return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0; }
    static string BasePath(string patchFile,IDictionary<string,object> meta) {
        object raw;if(meta==null || !meta.TryGetValue("previewBaseFile",out raw) || !(raw is string))return null;
        string name=(string)raw;if(!SafeName(name) || !name.EndsWith(".png",StringComparison.OrdinalIgnoreCase))return null;
        string directory=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(patchFile)),PreviewDirectory);
        if(!Directory.Exists(directory) || Reparse(directory))return null;
        string file=Path.Combine(directory,name);return File.Exists(file) && !Reparse(file)?file:null;
    }
    static bool Number(object raw,out double value) {
        value=0;if(raw==null || raw is string || raw is bool || raw is char || raw.GetType().IsEnum)return false;
        switch(Type.GetTypeCode(raw.GetType())) {
            case TypeCode.Byte:case TypeCode.SByte:case TypeCode.Int16:case TypeCode.UInt16:case TypeCode.Int32:case TypeCode.UInt32:case TypeCode.Int64:case TypeCode.UInt64:case TypeCode.Single:case TypeCode.Double:case TypeCode.Decimal:
                value=Convert.ToDouble(raw,CultureInfo.InvariantCulture);return !double.IsNaN(value) && !double.IsInfinity(value);
            default:return false;
        }
    }
    static bool Bounds(IDictionary<string,object> meta,string key,out double[] bounds) {
        bounds=null;object raw;if(meta==null || !meta.TryGetValue(key,out raw))return false;
        var values=raw as IList;if(values==null || values.Count!=4)return false;
        var result=new double[4];for(int i=0;i<4;i++)if(!Number(values[i],out result[i]) || Math.Abs(result[i])>MaximumCoordinate)return false;
        double width=result[2]-result[0],height=result[3]-result[1];
        if(width<=0 || height<=0 || width>MaximumCoordinate || height>MaximumCoordinate)return false;
        bounds=result;return true;
    }
    static bool Geometry(IDictionary<string,object> meta,out double[] frame,out double[] placement) {
        frame=null;placement=null;if(meta==null)return false;
        foreach(string key in new[]{"docWidth","docHeight"}) { object raw;double value;if(meta.TryGetValue(key,out raw) && (!Number(raw,out value) || value<=0 || value>MaximumCoordinate))return false; }
        return Bounds(meta,"previewBounds",out frame) && Bounds(meta,meta.ContainsKey("placementBounds")?"placementBounds":"bounds",out placement);
    }
    static void ValidateSize(int width,int height,int maximumSide) {
        if(width<1 || height<1 || width>maximumSide || height>maximumSide || (long)width*height>MaximumPixels)throw new ArgumentException("预览图片尺寸超出范围。");
    }
    static uint BigEndian(byte[] bytes,int at) { return ((uint)bytes[at]<<24)|((uint)bytes[at+1]<<16)|((uint)bytes[at+2]<<8)|bytes[at+3]; }
    static void CheckPngHeader(Stream stream,int maximumSide) {
        long previous=stream.Position;var header=new byte[24];int read=0;
        while(read<header.Length){int count=stream.Read(header,read,header.Length-read);if(count==0)break;read+=count;}stream.Position=previous;
        if(read<24 || header[0]!=137 || header[1]!=80 || header[2]!=78 || header[3]!=71 || header[4]!=13 || header[5]!=10 || header[6]!=26 || header[7]!=10 || BigEndian(header,8)!=13 || header[12]!=73 || header[13]!=72 || header[14]!=68 || header[15]!=82)throw new ArgumentException("预览图片不是有效 PNG。");
        uint width=BigEndian(header,16),height=BigEndian(header,20);
        if(width>int.MaxValue || height>int.MaxValue)throw new ArgumentException("预览图片尺寸无效。");ValidateSize((int)width,(int)height,maximumSide);
    }
    static FileStream OpenPng(string file,int maximumSide) {
        var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        try { if(stream.Length<1 || stream.Length>MaximumBytes)throw new ArgumentException("预览图片文件过大。");CheckPngHeader(stream,maximumSide);return stream; }
        catch { stream.Dispose();throw; }
    }
    static void Quality(Graphics graphics) {
        graphics.CompositingMode=CompositingMode.SourceOver;graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;graphics.PixelOffsetMode=PixelOffsetMode.HighQuality;
    }
    static void Draw(Graphics graphics,Image image,RectangleF destination) {
        using(var attributes=new ImageAttributes()){attributes.SetWrapMode(WrapMode.TileFlipXY);graphics.DrawImage(image,new[]{new PointF(destination.Left,destination.Top),new PointF(destination.Right,destination.Top),new PointF(destination.Left,destination.Bottom)},new RectangleF(0,0,image.Width,image.Height),GraphicsUnit.Pixel,attributes);}
    }
    public static string SaveBackground(string directory,string batchId,string dataUrl) {
        if(!SafeName(batchId))return "";
        const string prefix="data:image/png;base64,";
        if(dataUrl==null || !dataUrl.StartsWith(prefix,StringComparison.Ordinal) || dataUrl.Length-prefix.Length>((MaximumBytes+2)/3)*4)throw new ArgumentException("背景预览数据无效或过大。");
        string temporary=null;
        try {
            byte[] bytes=Convert.FromBase64String(dataUrl.Substring(prefix.Length));if(bytes.LongLength<1 || bytes.LongLength>MaximumBytes)throw new ArgumentException("背景预览数据无效或过大。");
            using(var stream=new MemoryStream(bytes,false)) {
                CheckPngHeader(stream,int.MaxValue);
                using(var source=Image.FromStream(stream,false,true)) {
                    ValidateSize(source.Width,source.Height,int.MaxValue);
                    double scale=Math.Min(1,1280.0/Math.Max(source.Width,source.Height));int width=Math.Max(1,(int)Math.Round(source.Width*scale)),height=Math.Max(1,(int)Math.Round(source.Height*scale));
                    using(var bitmap=new Bitmap(width,height,PixelFormat.Format32bppArgb)) {
                        using(var graphics=Graphics.FromImage(bitmap)){graphics.Clear(Color.Transparent);Quality(graphics);Draw(graphics,source,new RectangleF(0,0,width,height));}
                        string parent=Path.Combine(Path.GetFullPath(directory),PreviewDirectory);Directory.CreateDirectory(parent);if(Reparse(parent))throw new ArgumentException("预览目录不能指向其它位置。");
                        string name=batchId+"-base.png",file=Path.Combine(parent,name);if(File.Exists(file) && Reparse(file))throw new ArgumentException("预览文件不能指向其它位置。");
                        temporary=Path.Combine(parent,"."+name+"-"+Guid.NewGuid().ToString("N")+".tmp");
                        using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){bitmap.Save(output,ImageFormat.Png);output.Flush(true);}
                        if(File.Exists(file))File.Replace(temporary,file,null);else File.Move(temporary,file);temporary=null;return name;
                    }
                }
            }
        }catch(FormatException ex){throw new ArgumentException("背景预览编码无效。",ex);}
        catch(NotSupportedException ex){throw new ArgumentException("背景预览路径无效。",ex);}
        catch(ExternalException ex){throw new IOException("背景预览无法保存。",ex);}
        finally { if(temporary!=null)try{File.Delete(temporary);}catch{} }
    }
    static string Encode(Bitmap bitmap) { using(var stream=new MemoryStream()){bitmap.Save(stream,ImageFormat.Png);return "data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());} }
    static RectangleF Contain(double width,double height) { double scale=Math.Min(Width/width,Height/height);float w=(float)(width*scale),h=(float)(height*scale);return new RectangleF((Width-w)/2,(Height-h)/2,w,h); }
    static string Finish(Bitmap scene,RectangleF frame) {
        using(var bitmap=new Bitmap(Width,Height,PixelFormat.Format32bppArgb)) {
            using(var graphics=Graphics.FromImage(bitmap)) {
                graphics.Clear(FrameColor);graphics.SetClip(frame);
                using(var light=new SolidBrush(CheckerColor))for(int y=0;y<Height;y+=10)for(int x=0;x<Width;x+=10)if((x/10+y/10)%2==0)graphics.FillRectangle(light,x,y,10,10);
                graphics.ResetClip();graphics.DrawImageUnscaled(scene,0,0);
            }
            return Encode(bitmap);
        }
    }
    static string Legacy(Image patch) {
        RectangleF frame=Contain(patch.Width,patch.Height);
        using(var scene=new Bitmap(Width,Height,PixelFormat.Format32bppArgb)) {
            using(var graphics=Graphics.FromImage(scene)){graphics.Clear(Color.Transparent);Quality(graphics);graphics.SetClip(frame);Draw(graphics,patch,frame);}
            return Finish(scene,frame);
        }
    }
    internal static bool MaskRequired(IDictionary<string,object> meta){
        if(meta==null)return false;
        object correction;meta.TryGetValue("correction",out correction);
        var details=correction as IDictionary<string,object>;
        return meta.ContainsKey("layerMaskFile") || Json.Bool(meta,"requiresLayerMask") ||
            (details!=null && Json.Bool(details,"separateLayerMask"));
    }
    internal static string RequireMask(string patchFile,IDictionary<string,object> meta){
        if(!MaskRequired(meta))return "";
        try{
            string path=LayerMaskPath(patchFile,meta);
            if(path==null)throw new FileNotFoundException();
            using(var maskStream=OpenPng(path,32767))using(var mask=Image.FromStream(maskStream,false,true)){
                if(!Image.IsAlphaPixelFormat(mask.PixelFormat))throw new InvalidDataException();
                using(var patch=Image.FromFile(patchFile)){
                    if(!Json.Bool(meta,"inheritedMaskGrid") && (mask.Width!=patch.Width || mask.Height!=patch.Height))throw new InvalidDataException();
                }
            }
            return path;
        }catch(Exception ex){throw new InvalidDataException("LINK_MASK: 蒙版或图片缺失、损坏或尺寸不符，已阻止回填。请恢复原文件后重试。",ex);}
    }
    static string LayerMaskPath(string patchFile,IDictionary<string,object> meta) {
        object raw;if(meta==null || !meta.TryGetValue("layerMaskFile",out raw) || !(raw is string))return null;
        string name=(string)raw;if(!SafeName(name) || !name.EndsWith(".mask.png",StringComparison.OrdinalIgnoreCase))return null;
        string file=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(patchFile)),name);
        return File.Exists(file) && !Reparse(file)?file:null;
    }
    static Bitmap ApplyOptionalLayerMask(Image patch,string patchFile,IDictionary<string,object> meta) {
        string maskFile=LayerMaskPath(patchFile,meta);
        if(maskFile==null){if(MaskRequired(meta))throw new InvalidDataException("缺少选区蒙版，预览已暂停。");return null;}
        try {
            using(var maskStream=OpenPng(maskFile,32767))using(var mask=Image.FromStream(maskStream,false,true)) {
                if(!Image.IsAlphaPixelFormat(mask.PixelFormat) || (!Json.Bool(meta,"inheritedMaskGrid") && (mask.Width!=patch.Width || mask.Height!=patch.Height)))throw new InvalidDataException();
                var masked=new Bitmap(patch.Width,patch.Height,PixelFormat.Format32bppArgb);
                using(var g=Graphics.FromImage(masked)){g.CompositingMode=CompositingMode.SourceCopy;g.DrawImageUnscaled(patch,0,0);}
                using(var maskBmp=new Bitmap(patch.Width,patch.Height,PixelFormat.Format32bppArgb)) {
                    using(var mg=Graphics.FromImage(maskBmp)){mg.CompositingMode=CompositingMode.SourceCopy;mg.DrawImage(mask,0,0,patch.Width,patch.Height);}
                    var rect=new Rectangle(0,0,patch.Width,patch.Height);
                    var pd=masked.LockBits(rect,ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
                    var md=maskBmp.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                    try {
                        int bytes=Math.Abs(pd.Stride)*patch.Height;
                        byte[] pBuf=new byte[bytes],mBuf=new byte[bytes];
                        Marshal.Copy(pd.Scan0,pBuf,0,bytes);Marshal.Copy(md.Scan0,mBuf,0,bytes);
                        for(int i=3;i<bytes;i+=4)pBuf[i]=(byte)((pBuf[i]*mBuf[i]+127)/255);
                        Marshal.Copy(pBuf,0,pd.Scan0,bytes);
                    }finally{masked.UnlockBits(pd);maskBmp.UnlockBits(md);}
                }
                return masked;
            }
        }catch(Exception ex){throw new InvalidDataException("蒙版不可用，预览已暂停。",ex);}
    }
    public static string Thumbnail(string patchFile,IDictionary<string,object> meta) {
        try {
            using(var patchStream=OpenPng(patchFile,32767))using(var rawPatch=Image.FromStream(patchStream,false,true))using(var maskedPatch=ApplyOptionalLayerMask(rawPatch,patchFile,meta)) {
                Image patch=maskedPatch??rawPatch;
                ValidateSize(patch.Width,patch.Height,32767);
                try {
                    double[] bounds,placement;string file=BasePath(patchFile,meta);
                    if(file!=null && Geometry(meta,out bounds,out placement)) {
                        using(var baseStream=OpenPng(file,1280))using(var background=Image.FromStream(baseStream,false,true)) {
                            ValidateSize(background.Width,background.Height,1280);
                            RectangleF frame=Contain(bounds[2]-bounds[0],bounds[3]-bounds[1]);double scale=frame.Width/(bounds[2]-bounds[0]);
                            var target=new RectangleF((float)(frame.X+(placement[0]-bounds[0])*scale),(float)(frame.Y+(placement[1]-bounds[1])*scale),(float)((placement[2]-placement[0])*scale),(float)((placement[3]-placement[1])*scale));
                            using(var scene=new Bitmap(Width,Height,PixelFormat.Format32bppArgb)) {
                                using(var graphics=Graphics.FromImage(scene)){graphics.Clear(Color.Transparent);Quality(graphics);graphics.SetClip(frame);Draw(graphics,background,frame);Draw(graphics,patch,target);}
                                return Finish(scene,frame);
                            }
                        }
                    }
                }catch{} // A missing/corrupt optional sidecar never hides the patch.
                return Legacy(patch);
            }
        }catch{return "";}
    }
    // Requested explicitly by the inspector, never during polling. Render the
    // complete scene on a bounded canvas; do not enlarge the 320px thumbnail.
    public static object OriginalPreview(string patchFile,IDictionary<string,object> meta) {
        string file=BasePath(patchFile,meta);
        if(file==null)throw new FileNotFoundException("当前方案没有保存原图对比底图。");
        using(var stream=OpenPng(file,1280))using(var background=Image.FromStream(stream,false,true)) {
            ValidateSize(background.Width,background.Height,1280);
            RectangleF frame=Contain(background.Width,background.Height);
            using(var scene=new Bitmap(Width,Height,PixelFormat.Format32bppArgb)) {
                using(var graphics=Graphics.FromImage(scene)){graphics.Clear(Color.Transparent);Quality(graphics);graphics.SetClip(frame);Draw(graphics,background,frame);}
                return new{image=Finish(scene,frame),width=background.Width,height=background.Height,original=true};
            }
        }
    }
    public static object FullPreview(string patchFile,IDictionary<string,object> meta) {
        using(var patchStream=OpenPng(patchFile,32767))using(var rawPatch=Image.FromStream(patchStream,false,true))using(var maskedPatch=ApplyOptionalLayerMask(rawPatch,patchFile,meta)) {
            Image patch=maskedPatch??rawPatch;
            double[] bounds=null,placement=null;string file=BasePath(patchFile,meta);
            bool composite=file!=null && Geometry(meta,out bounds,out placement);
            if(!composite){bounds=new double[]{0,0,patch.Width,patch.Height};placement=bounds;}
            double w=bounds[2]-bounds[0],h=bounds[3]-bounds[1],scale=Math.Min(1,1600.0/Math.Max(w,h));
            int width=Math.Max(1,(int)Math.Round(w*scale)),height=Math.Max(1,(int)Math.Round(h*scale));
            using(var scene=new Bitmap(width,height,PixelFormat.Format32bppArgb)) {
                using(var graphics=Graphics.FromImage(scene)) {
                    graphics.Clear(Color.Transparent);Quality(graphics);
                    if(composite)using(var stream=OpenPng(file,1280))using(var background=Image.FromStream(stream,false,true))Draw(graphics,background,new RectangleF(0,0,width,height));
                    Draw(graphics,patch,new RectangleF((float)((placement[0]-bounds[0])*width/w),(float)((placement[1]-bounds[1])*height/h),(float)((placement[2]-placement[0])*width/w),(float)((placement[3]-placement[1])*height/h)));
                }
                return new{image=Encode(scene),width=width,height=height,bounded=true};
            }
        }
    }
    static string Stamp(string file) {
        if(file==null)return "missing";var info=new FileInfo(file);return info.Exists?info.Length.ToString(CultureInfo.InvariantCulture)+":"+info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture):"missing";
    }
    static string BoundsKey(IDictionary<string,object> meta,string key) {
        double[] bounds;return Bounds(meta,key,out bounds)?string.Join(",",Array.ConvertAll(bounds,value=>value.ToString("R",CultureInfo.InvariantCulture))):"invalid";
    }
    internal static string Fingerprint(string patchFile,IDictionary<string,object> meta) {
        try {
            string file=BasePath(patchFile,meta),baseName=meta==null?"":Json.Str(meta,"previewBaseFile");
            string geometry=meta==null?"":BoundsKey(meta,"previewBounds")+"|"+BoundsKey(meta,meta.ContainsKey("placementBounds")?"placementBounds":"bounds");
            foreach(string key in new[]{"docWidth","docHeight"}){object raw=null;double number;bool present=meta!=null && meta.TryGetValue(key,out raw);geometry+="|"+(!present?"missing":Number(raw,out number)?number.ToString("R",CultureInfo.InvariantCulture):"invalid");}
            return Stamp(patchFile)+"|"+MaskRequired(meta)+"|"+Stamp(LayerMaskPath(patchFile,meta))+"|"+baseName+"|"+Stamp(file)+"|"+geometry;
        }catch{return "unavailable";}
    }
}
}
