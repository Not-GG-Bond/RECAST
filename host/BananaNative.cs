using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PSAICanvas {
public sealed partial class ApiClient {
    public async Task<string> LayerFiles(Map config,string key,string text,string image,string root,CancellationToken token) {
        var prompt="Decompose this image into 2 to 6 separate full-canvas PNG images, exactly aligned. First output one opaque clean background with occlusions filled, then one transparent RGBA PNG per object from back to front. Preserve original positions, scale and appearance. No contact sheet, checkerboard or composite. "+text;
        Directory.CreateDirectory(root);
        var images=await GenerateGemini(config,key,prompt,new[]{image},token,"","",null,true).ConfigureAwait(false);
        var dir=Path.Combine(root,"Banana3-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        for(int i=0;i<images.Length;i++) {
            var bytes=DecodeImage(images[i]).Value;
            File.WriteAllBytes(Path.Combine(dir,(i+1).ToString("00")+(ImageMime(bytes)=="image/jpeg"?".jpg":".png")),bytes);
        }
        return dir;
    }
    public static string[] CheckLayers(string dir,int w,int h,Action<Bitmap> onValidated=null,CancellationToken token=default(CancellationToken)) {
        var files=Directory.GetFiles(dir).Where(x=>x.EndsWith(".png") || x.EndsWith(".jpg")).OrderBy(x=>x).ToArray();
        if(files.Length<2 || files.Length>6)throw new Exception("渠道返回了 "+files.Length+" 张图，需要 2 到 6 张。");
        Size size=Size.Empty;
        foreach(var file in files)using(var bmp=new Bitmap(file)) {
            if(size.IsEmpty)size=bmp.Size;
            bool jpegBackground=file==files[0] && bmp.RawFormat.Guid==ImageFormat.Jpeg.Guid;
            if((!jpegBackground && bmp.RawFormat.Guid!=ImageFormat.Png.Guid) || bmp.Size!=size || Math.Abs((double)bmp.Width*h/bmp.Height/w-1)>.01)throw new Exception("图层格式、尺寸或比例不符。");
            token.ThrowIfCancellationRequested();
            if(jpegBackground){if(onValidated!=null)onValidated(bmp);continue;}
            var bits=bmp.LockBits(new Rectangle(Point.Empty,size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            bool clear=false,ink=false;
            try {
                var row=new int[size.Width];
                for(int y=0;y<size.Height && !(clear&&ink);y++) {
                    token.ThrowIfCancellationRequested();
                    System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),row,0,row.Length);
                    foreach(int pixel in row){uint a=(uint)pixel>>24;clear|=a<128;ink|=a>0;}
                }
            }finally{bmp.UnlockBits(bits);}
            if(!ink || clear==(file==files[0]))throw new Exception("背景或前景透明通道不符合分层要求。");
            if(onValidated!=null)onValidated(bmp);
        }
        return files;
    }
    internal static string BinarySelection(string url,int width,int height) {
        using(var stream=new MemoryStream(DecodeImage(url).Value))
        using(var mask=new Bitmap(stream))
        using(var png=new MemoryStream()) {
            if(mask.Width!=width || mask.Height!=height || (long)width*height>4194304) throw new Exception("选区底图需与蒙版等大且不超过 419 万像素，请缩小选区。");
            var area=new Rectangle(0,0,width,height);
            var bits=mask.LockBits(area,ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
            var row=new int[width];int white=0;
            try {
                for(int y=0;y<height;y++) {
                    var ptr=IntPtr.Add(bits.Scan0,y*bits.Stride);
                    System.Runtime.InteropServices.Marshal.Copy(ptr,row,0,width);
                    // RECAST stores inverse selection coverage in alpha.
                    for(int x=0;x<width;x++) {
                        bool edit=((uint)row[x]>>24)<128;
                        if(edit)white++;
                        row[x]=edit?-1:unchecked((int)0xff000000);
                    }
                    System.Runtime.InteropServices.Marshal.Copy(row,0,ptr,width);
                }
            } finally {mask.UnlockBits(bits);}
            if(white==0 || white==width*height)throw new Exception("请创建有明确内外区域的选区。");
            mask.Save(png,ImageFormat.Png);return Convert.ToBase64String(png.ToArray());
        }
    }
    internal static Map BananaPayload(string op,string text,Map capture) {
        var input=new List<object>();var format=new Map{{"type","image"},{"image_size","2K"},{"mime_type","image/png"}};
        var body=new Map{{"model",ModelCatalog.Banana3},{"input",input},{"response_format",format},{"store",false}};
        bool scale=new[]{"2K","4K","8K"}.Contains(op);
        if(!scale && !new[]{"mask","transparent","extract","layers","svg"}.Contains(op))throw new Exception("不支持的专项任务。");
        if(op!="transparent") {
            string payload;var image=DecodeImage(Json.Str(capture,"image"),out payload);
            var part=new Map{{"type","image"},{"mime_type",image.Key},{"data",payload}};input.Add(part);
            using(var ms=new MemoryStream(image.Value))using(var bmp=Image.FromStream(ms)) {
                int w=bmp.Width,h=bmp.Height;
                if(scale && (Math.Min(w,h)<16 || Math.Max(w,h)>16384 || (long)w*h>67108864 || Math.Max(w,h)>8*Math.Min(w,h)))throw new Exception("当前尺寸或比例不支持直接放大。");
                if(op=="8K" && Math.Max(w,h)<4096 && ((w+31)/32)*((h+31)/32)<=2048)throw new Exception("原图过小，请先单独放大至 2K。");
                if(op=="mask") {
                    part["annotations"]=new[]{new{type="image_metadata",reference_type="base_image"}};
                    input.Add(new{type="image",mime_type="image/png",data=BinarySelection(Json.Str(capture,"mask"),w,h),annotations=new[]{new{type="image_metadata",reference_type="mask"}}});
                }
            }
        }
        if(op=="extract" || op=="transparent")format["background"]="transparent";
        if(op=="extract")text="提取主体，保持原画布位置和比例，输出透明背景。"+text;
        if(op=="layers")text="拆分为 3 至 6 张同尺寸、逐像素对齐的独立 PNG。先返回补全遮挡的背景，再按从后向前的顺序分别返回透明元素。不要拼图。"+text;
        if(op=="svg"){format.Remove("mime_type");text="将原图转换为分组可编辑的 SVG，保留文字与布局。"+text;}
        if(scale || op=="svg")body["generation_config"]=new{image_config=new{task=scale?"upscale":"svg_layering"}};
        if(scale)format["image_size"]=op;
        else {
            if(String.IsNullOrWhiteSpace(text))throw new Exception("请输入提示词。");
            input.Add(new{type="text",text=text});body["response_modalities"]=new[]{"text","image"};
        }
        return body;
    }
    internal async Task<Map> BananaSend(Map config,string key,Map body,CancellationToken token) {
        var route=new Map(config);route["geminiPath"]="/v1beta/interactions";
        var url=GeminiEndpoint(route);
        if(url.Authority!=GeminiEndpoint(config).Authority)throw new Exception("专项请求地址不一致。");
        var content=new StringContent(Json.Encode(body),Encoding.UTF8,"application/json");
        token.ThrowIfCancellationRequested();return await Send(url,content,key,token,true,null,true);
    }
    internal static string SaveBanana(Map response,string root,string op) {
        var dir=Path.Combine(root,"Banana3-"+Guid.NewGuid().ToString("N"));int count=0;bool svg=false;
        foreach(var step in Json.Array(response,"steps").OfType<Map>().Where(s=>Json.Str(s,"type")=="model_output")) {
            foreach(var part in Json.Array(step,"content").OfType<Map>().Where(p=>Json.Str(p,"type")=="image")) {
                string mime=Json.Str(part,"mime_type");bool vector=mime=="image/svg+xml" && op=="svg";
                if(!vector && mime!="image/png")continue;
                var bytes=Convert.FromBase64String(Json.Str(part,"data"));
                if(vector){if(!Encoding.UTF8.GetString(bytes).Contains("<svg"))throw new Exception("无效 SVG。");svg=true;}
                else using(var stream=new MemoryStream(bytes))using(var img=Image.FromStream(stream)) {
                    if(img.RawFormat.Guid!=ImageFormat.Png.Guid)throw new Exception("返回文件不是 PNG。");
                }
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir,(++count).ToString("00")+(vector?".svg":".png")),bytes);
            }
        }
        if(count==0)throw new Exception("渠道未返回专项图片，请检查 Interactions 支持情况。未自动重发。");
        if((op=="svg"&&!svg)||(op=="layers"&&count<2))throw new Exception("专项结果不完整，已保留收到的文件："+dir);
        return dir;
    }
}
public sealed partial class FillBar {
    async Task<object> BananaNative(Map data) {
        if(!startupMode.AllowPaidRequests || !startupMode.AllowPhotoshopReads || job!=null || capturingReference || placing)throw new Exception("当前无法提交任务。");
        var snapshot=new Map(settings);var key=apiKey;
        if(Json.Str(snapshot,"generationChannel","api")!="api" || Json.Str(snapshot,"imageModel")!=ModelCatalog.Banana3 || Json.Str(snapshot,"imageProtocol")!="gemini" || String.IsNullOrWhiteSpace(key))throw new Exception("请选择 API 的 Banana 3 并配置密钥。");
        string op=Json.Str(data,"op"),text=Json.Str(data,"prompt"),root=Json.Str(snapshot,"outputDirectory");
        if(String.IsNullOrWhiteSpace(root))root=FilePath("outputs");
        Directory.CreateDirectory(root);
        job=new CancellationTokenSource(TimeSpan.FromMinutes(11));jobClock.Restart();var token=job.Token;
        try {
            Status("Banana 3 · 准备专项任务","capture");await Task.Yield();
            var capture=op=="transparent"?null:op=="layers"?FillCapture.CaptureStudio(FilePath("temp")):FillCapture.CaptureCreation(FilePath("temp"),op=="mask"?"selection":"current");
            if(op=="layers") {
                var meta=(Map)capture["meta"];
                Status("Banana 3 · 正在分层","generate");
                string folderPath=await Task.Run(()=>api.LayerFiles(snapshot,key,text,Json.Str(capture,"image"),root,token),token);
                try {
                    var files=await Task.Run(()=>ApiClient.CheckLayers(folderPath,Convert.ToInt32(meta["docWidth"]),Convert.ToInt32(meta["docHeight"]),null,token),token);
                    token.ThrowIfCancellationRequested();
                    placing=true;
                    FillCapture.ImportLayers(meta,files);
                }catch(Exception ex){throw new Exception(ex.Message+" 请检查 PS，文件保存在："+folderPath);}
                finally{placing=false;}
                Status("智能分层已回填","complete");return folderPath;
            }
            var body=await Task.Run(()=>ApiClient.BananaPayload(op,text,capture),token);
            Status("Banana 3 · 正在处理","generate");
            var response=await api.BananaSend(snapshot,key,body,token);
            var dir=await Task.Run(()=>ApiClient.SaveBanana(response,root,op));
            Status("Banana 3 · 已保存到结果目录","complete");return dir;
        } catch {Status("专项任务未完成，未自动重发","error");throw;}
        finally {jobClock.Stop();job.Dispose();job=null;Status();}
    }
}
}
