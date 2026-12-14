using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
namespace PSAICanvas {
public static class ClipboardReference {
    static object Item(byte[] bytes,string name){if(bytes.Length>30*1024*1024)throw new Exception("剪贴板参考图超过 30 MB，请裁剪后添加。");return new{name=name,dataUrl=ApiClient.DataUrl(bytes)};}
    public static object[] Read(int available){return ReadData(Clipboard.GetDataObject(),available);}
    // Separated so regression tests never overwrite or poll the user's clipboard.
    public static object[] ReadData(IDataObject data,int available) {
        if(data==null)return new object[0];var items=new List<object>();
        if(data.GetDataPresent(DataFormats.FileDrop)) {
            var paths=(data.GetData(DataFormats.FileDrop) as string[]??new string[0]).Where(p=>new[]{".png",".jpg",".jpeg",".webp"}.Contains(Path.GetExtension(p).ToLowerInvariant())).ToArray();
            if(paths.Length>available)throw new Exception("参考图数量已满，请先移除一张再粘贴。");
            foreach(string path in paths){if(new FileInfo(path).Length>30*1024*1024)throw new Exception("复制的参考图超过 30 MB。");items.Add(Item(File.ReadAllBytes(path),Path.GetFileName(path)));}
            return items.ToArray();
        }
        foreach(string format in new[]{"PNG","image/png"})if(data.GetDataPresent(format)) {
            var stream=data.GetData(format) as MemoryStream;
            if(stream!=null){if(available<1)throw new Exception("参考图数量已满，请先移除一张再粘贴。");return new[]{Item(stream.ToArray(),"剪贴板图片.png")};}
        }
        if(data.GetDataPresent(DataFormats.Bitmap)) {
            if(available<1)throw new Exception("参考图数量已满，请先移除一张再粘贴。");
            var image=data.GetData(DataFormats.Bitmap) as Image;
            if(image!=null){if((long)image.Width*image.Height>64000000)throw new Exception("剪贴板图片超过 6400 万像素。");using(var stream=new MemoryStream()){image.Save(stream,ImageFormat.Png);return new[]{Item(stream.ToArray(),"剪贴板图片.png")};}}
        }
        return new object[0];
    }
}
}
