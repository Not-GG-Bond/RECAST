using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Reflection;
using PSAICanvas;
public class IrregularChannelGuideTests:MarshalByRefObject {
 static int checks;
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
 static string Data(Bitmap b){using(var s=new MemoryStream()){b.Save(s,ImageFormat.Png);return "data:image/png;base64,"+Convert.ToBase64String(s.ToArray());}}
 public static int Main(string[] a){var d=AppDomain.CreateDomain("guide",null,new AppDomainSetup{ApplicationBase=a[0]});try{var x=(IrregularChannelGuideTests)d.CreateInstanceFromAndUnwrap(typeof(IrregularChannelGuideTests).Assembly.Location,typeof(IrregularChannelGuideTests).FullName);x.Run(a[1]);return 0;}catch(Exception e){Console.WriteLine(e);return 1;}finally{AppDomain.Unload(d);}}
 public void Run(string output){
  Directory.CreateDirectory(output);
  using(var mask=new Bitmap(120,100,PixelFormat.Format32bppArgb)){
   using(var g=Graphics.FromImage(mask)){g.Clear(Color.Black);g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;g.FillPolygon(new SolidBrush(Color.Transparent),new[]{new Point(10,10),new Point(110,10),new Point(110,45),new Point(75,45),new Point(75,90),new Point(10,90)});g.FillRectangle(Brushes.Black,25,25,25,25);}
   string data=Data(mask);string[] images={"original","product-reference","scene-context"};var result=ApiClient.ReferenceEditImages(images,data);
   Check(result.Length==4&&result[0]==images[0]&&result[1]==images[1]&&result[2]==images[2],"original and product reference order unchanged; guide appended last");
   byte[] bytes=Convert.FromBase64String(result[3].Split(',')[1]);File.WriteAllBytes(Path.Combine(output,"visual-guide.png"),bytes);mask.Save(Path.Combine(output,"alpha-mask.png"));
   using(var m=new Bitmap(new MemoryStream(bytes))){Check(m.Size==mask.Size,"guide and source coordinates match");Check(m.GetPixel(15,15).R==255,"editable concavity is white");Check(m.GetPixel(100,70).R==0,"concave excluded area stays black");Check(m.GetPixel(30,30).R==0,"protected inner hole stays black");Check(m.GetPixel(15,15).A==255&&m.GetPixel(30,30).A==255,"guide is opaque");}
   Check(Data(mask)==data,"return alpha mask not changed");
   Check(Object.ReferenceEquals(ApiClient.ReferenceEditImages(images,null),images),"no mask full-image request unchanged");
   string p=ApiClient.ReferenceEditPrompt("replace blue with red",data,"rectangle coordinates");Check(p.Contains("最后一张")&&p.Contains("rectangle coordinates")&&p.Contains("replace blue with red"),"external edit instructions include guide, context coordinates and user intent");
   Check(ApiClient.ReferenceEditPrompt("unchanged",null,null)=="unchanged","unmasked prompt unchanged");
   bool blocked=false;try{FlowithJobs.ValidateInputs(new FlowithModelInfo{supportsImageInput=true,maxReferenceImages=3},result.Length);}catch{blocked=true;}Check(blocked,"appended guide counts against declared provider capacity before submitting");
  }Console.WriteLine(checks+" checks passed");
 }
}
