using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using PSAICanvas;
class PsdSelectionMaskTests {
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void U16(Stream stream,int value){stream.WriteByte((byte)(value>>8));stream.WriteByte((byte)value);}
    static void U32(Stream stream,uint value){U16(stream,(int)(value>>16));U16(stream,(int)value);}
    static byte[] Row(byte[] pixels){using(var s=new MemoryStream()){bool same=true;foreach(byte p in pixels)if(p!=pixels[0])same=false;if(same){s.WriteByte(unchecked((byte)(1-pixels.Length)));s.WriteByte(pixels[0]);}else{s.WriteByte((byte)(pixels.Length-1));s.Write(pixels,0,pixels.Length);}s.WriteByte(128);return s.ToArray();}}
    static byte[] Fixture(int version,int compression,int channels=5){
        int width=8,height=2;byte[] selection={0,0,0,64,128,192,255,255,31,31,31,31,31,31,31,31};
        using(var file=new MemoryStream()) {
            U32(file,0x38425053);U16(file,version);file.Write(new byte[6],0,6);U16(file,channels);U32(file,(uint)height);U32(file,(uint)width);U16(file,8);U16(file,3);
            U32(file,3);file.Write(new byte[3],0,3);U32(file,4);file.Write(new byte[4],0,4);if(version==2)U32(file,0);U32(file,2);file.Write(new byte[2],0,2);U16(file,compression);
            using(var planes=new MemoryStream()) {
                for(int c=0;c<channels;c++)for(int y=0;y<height;y++)for(int x=0;x<width;x++)planes.WriteByte(c==channels-1?selection[y*width+x]:(byte)(17+c));
                byte[] raw=planes.ToArray();
                if(compression==0)file.Write(raw,0,raw.Length);
                else if(compression==1) {
                    byte[][] rows=new byte[channels*height][];
                    for(int c=0;c<channels;c++)for(int y=0;y<height;y++){var row=new byte[width];Buffer.BlockCopy(raw,(c*height+y)*width,row,0,width);rows[c*height+y]=Row(row);if(version==1)U16(file,rows[c*height+y].Length);else U32(file,(uint)rows[c*height+y].Length);}
                    foreach(var row in rows)file.Write(row,0,row.Length);
                } else {
                    if(compression==3)for(int row=0;row<channels*height;row++)for(int x=width-1;x>0;x--)raw[row*width+x]=unchecked((byte)(raw[row*width+x]-raw[row*width+x-1]));
                    file.WriteByte(0x78);file.WriteByte(0x9c);
                    using(var compressed=new MemoryStream()){using(var zip=new DeflateStream(compressed,CompressionMode.Compress,true))zip.Write(raw,0,raw.Length);var bytes=compressed.ToArray();file.Write(bytes,0,bytes.Length);}
                    uint a=1,b=0;foreach(byte p in raw){a=(a+p)%65521;b=(b+a)%65521;}U32(file,(b<<16)|a);
                }
            }
            return file.ToArray();
        }
    }
    static Bitmap Mask(int width,int height,Rectangle protectedArea) {
        var mask=new Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using(var graphics=Graphics.FromImage(mask)){graphics.Clear(Color.Transparent);using(var brush=new SolidBrush(Color.FromArgb(255,61,127,193)))graphics.FillRectangle(brush,protectedArea);}
        return mask;
    }
    static bool SameRgb(Bitmap before,Bitmap after) {
        if(before.Width!=after.Width || before.Height!=after.Height)return false;
        for(int y=0;y<before.Height;y++)for(int x=0;x<before.Width;x++) {
            Color a=before.GetPixel(x,y),b=after.GetPixel(x,y);
            if(a.R!=b.R || a.G!=b.G || a.B!=b.B)return false;
        }
        return true;
    }
    static void WiderOverlap() {
        foreach(double fraction in new[]{.1,.12,.15,.18}) {
            string label=(fraction*100).ToString("0",System.Globalization.CultureInfo.InvariantCulture)+"%";
            const int left=40,top=30,right=440,bottom=230;
            int insetX=(int)Math.Round(400*fraction),insetY=(int)Math.Round(200*fraction);
            using(var mask=Mask(480,260,new Rectangle(left,top,right-left,bottom-top))) {
                mask.SetPixel(240,130,Color.FromArgb(0,31,79,151));
                mask.SetPixel(241,130,Color.FromArgb(128,47,103,181));
                using(var before=(Bitmap)mask.Clone()) {
                    PsdSelectionMask.OpenOutpaintOverlap(mask,fraction);
                    int xRim=(int)Math.Floor(insetX*.75),yRim=(int)Math.Floor(insetY*.75),xFeather=(int)Math.Round(insetX*.875),yFeather=(int)Math.Round(insetY*.875);
                    Check(mask.GetPixel(left+xRim,130).A==0 && mask.GetPixel(right-1-xRim,130).A==0 && mask.GetPixel(240,top+yRim).A==0 && mask.GetPixel(240,bottom-1-yRim).A==0,label+" opens proportional "+insetX+"px horizontal / "+insetY+"px vertical inner bands with fully editable outer rims");
                    Check(mask.GetPixel(left+xFeather,130).A>0 && mask.GetPixel(left+xFeather,130).A<255 && mask.GetPixel(240,top+yFeather).A>0 && mask.GetPixel(240,top+yFeather).A<255,label+" feathers only the inner quarter of the requested band");
                    bool core=true;
                    for(int y=top+insetY;y<bottom-insetY && core;y++)for(int x=left+insetX;x<right-insetX;x++) {
                        Color original=before.GetPixel(x,y);if(original.A!=255)continue;
                        if(mask.GetPixel(x,y).ToArgb()!=original.ToArgb()){core=false;break;}
                    }
                    Check(core && mask.GetPixel(left+insetX,130).A==255 && mask.GetPixel(right-1-insetX,130).A==255 && mask.GetPixel(240,top+insetY).A==255 && mask.GetPixel(240,bottom-1-insetY).A==255,label+" keeps every opaque protected-core RGBA pixel exact beginning at the requested inset");
                    Check(mask.GetPixel(240,130).A==0 && mask.GetPixel(241,130).A==0 && mask.GetPixel(239,130).A==255 && mask.GetPixel(242,130).A==255,label+" preserves editable internal holes without opening neighboring opaque pixels");
                    Check(SameRgb(before,mask),label+" changes alpha only and preserves all mask RGB bytes and native coordinates");
                    Check(mask.GetPixel(0,0).ToArgb()==before.GetPixel(0,0).ToArgb() && mask.GetPixel(479,259).ToArgb()==before.GetPixel(479,259).ToArgb(),label+" retains existing outer blank-canvas RGBA pixels");
                }
            }
            foreach(string side in new[]{"left","right","top","bottom"}) {
                Rectangle area=side=="left"?new Rectangle(100,0,400,400):side=="right"?new Rectangle(0,0,400,400):side=="top"?new Rectangle(0,100,500,300):new Rectangle(0,0,500,300);
                using(var mask=Mask(500,400,area)) {
                    PsdSelectionMask.OpenOutpaintOverlap(mask,fraction);
                    bool horizontal=side=="left" || side=="right";int inset=(int)Math.Round((horizontal?area.Width:area.Height)*fraction),cross=horizontal?200:250;
                    int edge=side=="left"?area.Left:side=="right"?area.Right-1:side=="top"?area.Top:area.Bottom-1;
                    int inward=(side=="left" || side=="top")?1:-1;
                    Color atEdge=horizontal?mask.GetPixel(edge,cross):mask.GetPixel(cross,edge);
                    Color atCore=horizontal?mask.GetPixel(edge+inward*inset,cross):mask.GetPixel(cross,edge+inward*inset);
                    bool untouched;
                    if(horizontal)untouched=mask.GetPixel(250,0).A==255 && mask.GetPixel(250,399).A==255 && mask.GetPixel(side=="left"?499:0,200).A==255;
                    else untouched=mask.GetPixel(0,200).A==255 && mask.GetPixel(499,200).A==255 && mask.GetPixel(250,side=="top"?399:0).A==255;
                    Check(atEdge.A==0 && atCore.A==255 && untouched,label+" opens only the real "+side+" canvas expansion edge, preserving the other three document boundaries");
                }
            }
        }
        foreach(double invalid in new[]{0,-.01,.180001,.25,1,double.NaN,double.PositiveInfinity,double.NegativeInfinity}) {
            using(var mask=Mask(30,20,new Rectangle(5,5,20,10)))using(var before=(Bitmap)mask.Clone()) {
                bool rejected=false;try{PsdSelectionMask.OpenOutpaintOverlap(mask,invalid);}catch(ArgumentOutOfRangeException){rejected=true;}
                bool intact=SameRgb(before,mask);
                for(int y=0;y<mask.Height && intact;y++)for(int x=0;x<mask.Width;x++)if(mask.GetPixel(x,y).A!=before.GetPixel(x,y).A){intact=false;break;}
                Check(rejected && intact,"invalid overlap rejects before changing any mask RGBA byte: "+invalid);
            }
        }
    }
    static void Main(string[] args){
        string directory=Path.GetFullPath(args[0]);Directory.CreateDirectory(directory);string file=Path.Combine(directory,"selection-reader.psd");
        try {
            foreach(int version in new[]{1,2})foreach(int compression in new[]{0,1,2,3}) {
                File.WriteAllBytes(file,Fixture(version,compression));string data=PsdSelectionMask.Read(file);
                using(var stream=new MemoryStream(Convert.FromBase64String(data.Substring(data.IndexOf(',')+1))))using(var mask=new Bitmap(stream)) {
                    Check(mask.Width==8 && mask.Height==2 && mask.GetPixel(0,0).A==255 && mask.GetPixel(3,0).A==191 && mask.GetPixel(4,0).A==127 && mask.GetPixel(6,0).A==0 && mask.GetPixel(0,1).A==224,"PSD/PSB last selection alpha, feathering and polarity: version "+version+", compression "+compression);
                }
            }
            foreach(byte[] invalid in new[]{new byte[10],Fixture(1,0,3),new byte[]{0x38,0x42,0x50,0x53,0,3}}) {
                File.WriteAllBytes(file,invalid);bool failed=false;try{PsdSelectionMask.Read(file);}catch(Exception ex){if(ex is InvalidDataException || ex is EndOfStreamException)failed=true;else throw;}
                Check(failed,"invalid or missing alpha data is rejected");
            }
            using(var mask=new Bitmap(500,400,System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
                using(var g=Graphics.FromImage(mask)){g.Clear(Color.Transparent);g.FillRectangle(Brushes.White,50,50,400,300);}
                // Preserve a hole well inside the protected core.
                mask.SetPixel(250,200,Color.Transparent);
                mask.SetPixel(251,200,Color.FromArgb(128,255,255,255));
                PsdSelectionMask.OpenOutpaintOverlap(mask,.08);
                Check(mask.GetPixel(0,0).A==0 && mask.GetPixel(50,200).A==0 && mask.GetPixel(449,200).A==0,"new canvas and original outer edge remain fully editable");
                Check(mask.GetPixel(73,200).A==0 && mask.GetPixel(80,200).A>0 && mask.GetPixel(80,200).A<255 && mask.GetPixel(82,200).A==255,"8% horizontal overlap has a fully editable rim, feather, and exact protected core");
                Check(mask.GetPixel(200,67).A==0 && mask.GetPixel(200,72).A>0 && mask.GetPixel(200,72).A<255 && mask.GetPixel(200,74).A==255,"8% vertical overlap uses original height rather than a fixed pixel band");
                Check(mask.GetPixel(250,200).A==0 && mask.GetPixel(251,200).A==0 && mask.GetPixel(249,200).A==255,"internal translucent edges stay fully editable without eroding neighboring opaque core");
            }
            using(var mask=new Bitmap(400,200,System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
                using(var g=Graphics.FromImage(mask)){g.Clear(Color.Transparent);g.FillRectangle(Brushes.White,0,0,300,200);}
                PsdSelectionMask.OpenOutpaintOverlap(mask,.08);
                Check(mask.GetPixel(0,0).A==255 && mask.GetPixel(0,199).A==255 && mask.GetPixel(299,100).A==0 && mask.GetPixel(275,100).A==255,"one-sided canvas expansion only opens the side bordering new blank canvas");
            }
            using(var mask=new Bitmap(3000,2000,System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
                using(var g=Graphics.FromImage(mask)){g.Clear(Color.Transparent);g.FillRectangle(Brushes.White,250,250,2500,1500);}
                PsdSelectionMask.OpenOutpaintOverlap(mask,.08);
                Check(mask.GetPixel(390,1000).A==0 && mask.GetPixel(450,1000).A==255 && mask.GetPixel(1500,370).A==255,"large outpaint opens a proportional 200px/120px rim without the old 80px native cap");
            }
            WiderOverlap();
        }finally{if(File.Exists(file))File.Delete(file);}
    }
}
