using System;
using System.Drawing;
using System.Reflection;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.IO;
using PSAICanvas;
using Map=System.Collections.Generic.Dictionary<string,object>;
class ReturnPixelsTests {
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static Map Render(string f,params double[] bounds){return (Map)typeof(FillResult).Assembly.GetType("PSAICanvas.ReturnPixels").GetMethod("Render").Invoke(null,new object[]{f,new Map{{"bounds",bounds},{"docWidth",10000},{"docHeight",10000}}});}
    static void Main(){
        string f=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".png");
        try{
            using(var img=new Bitmap(2,2)){img.SetPixel(0,0,Color.FromArgb(255,255,17,5));img.SetPixel(1,0,Color.FromArgb(128,14,64,200));img.SetPixel(1,1,Color.Blue);img.Save(f,ImageFormat.Png);}
            var result=Render(f,12,23,14,25);var rgba=Convert.FromBase64String((string)result["rgba"]);
            Check((int)result["left"]==12&&(int)result["top"]==23&&rgba.Length==16,"Pixel position and count");
            Check(rgba[0]==255&&rgba[1]==17&&rgba[2]==5&&rgba[3]==255&&rgba[7]==128&&rgba[11]==0&&rgba[14]==255,"RGB order, transparent and partial alpha");
            var clipped=Render(f,-1,-1,1,1);var pixel=Convert.FromBase64String((string)clipped["rgba"]);
            Check((int)clipped["left"]==0&&pixel.Length==4&&pixel[2]==255&&pixel[3]==255,"Expanded bleed is clipped instead of squeezed");
            Check(Render(f,0,0,9000,9000)==null&&Render(f,0,0,0,1)==null&&Render(f,0,Double.NaN,1,1)==null,"Reject unsafe geometry before allocation");
        }finally{if(File.Exists(f))File.Delete(f);}
    }
}
