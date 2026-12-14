using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using PSAICanvas;
class ImagePreviewTests {
    static int passes;
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);passes++;Console.WriteLine("PASS: "+label);}
    [STAThread]static void Main(){try{Run();Console.WriteLine(passes+" PASS, 0 FAIL");}catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
    static void Run(){
        string data;using(var image=new Bitmap(1280,720))using(var graphics=Graphics.FromImage(image))using(var stream=new MemoryStream()){graphics.Clear(Color.CornflowerBlue);image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);data="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());}
        using(var viewer=new ImagePreviewWindow("Original.png",data,"dark")){
            var surface=viewer.Controls.OfType<ImagePreviewWindow.PreviewSurface>().Single();surface.Dock=DockStyle.None;surface.Size=new Size(640,360);surface.Fit();
            Check(surface.ImageWidth==1280 && surface.ImageHeight==720 && surface.Zoom<.5f,"Fit changes only the display scale and retains the original pixel dimensions");
            surface.Actual();Check(surface.Zoom==1,"100 percent displays the native pixel scale");
            var point=new PointF(200,140);var x=typeof(ImagePreviewWindow.PreviewSurface).GetField("x",BindingFlags.NonPublic|BindingFlags.Instance);var y=typeof(ImagePreviewWindow.PreviewSurface).GetField("y",BindingFlags.NonPublic|BindingFlags.Instance);
            float beforeX=(point.X-(float)x.GetValue(surface))/surface.Zoom,beforeY=(point.Y-(float)y.GetValue(surface))/surface.Zoom;
            surface.ZoomAt(1.25f,point);Check(Math.Abs((point.X-(float)x.GetValue(surface))/surface.Zoom-beforeX)<.01 && Math.Abs((point.Y-(float)y.GetValue(surface))/surface.Zoom-beforeY)<.01,"Wheel zoom preserves the image point under the cursor");
            surface.ZoomAt(1000,point);Check(surface.Zoom==16,"Zoom has a bounded upper scale");surface.ZoomAt(.000001f,point);Check(surface.Zoom==.01f,"Zoom has a bounded lower scale");surface.Fit();
            using(var rendered=new Bitmap(640,360)){surface.DrawToBitmap(rendered,new Rectangle(0,0,640,360));Check(rendered.GetPixel(320,180).ToArgb()==Color.CornflowerBlue.ToArgb(),"Viewer paints the original RGB pixels without applying a color preset");}
            typeof(ImagePreviewWindow).GetMethod("ApplyTheme",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(viewer,new object[]{"light"});Check(viewer.BackColor.R>240,"Preview follows the plugin light theme");
            Check(!viewer.Visible && viewer.Owner==null && viewer.ShowInTaskbar==false,"Native renderer tests do not show windows or open an external application");
        }
    }
}
