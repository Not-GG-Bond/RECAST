// Run against the 1536x2752 product photo. Default: real pointer events on an isolated canvas.
// Optional RECAST_TEST_MASKS replays the same packed silhouette on two builds.
using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
partial class StudioPreview {
    static void DirectTest(UserControl page,Bitmap source,string output){
        Directory.CreateDirectory(output);
        var size=source.Size;var map=Read<object>(page,"map");var picked=Read<HashSet<int>>(page,"picked");
        bool automatic=String.IsNullOrEmpty(Environment.GetEnvironmentVariable("RECAST_TEST_MASKS"));
        var view=(Rectangle)page.GetType().GetMethod("View",Flags).Invoke(page,null);
        Point pt=Point.Empty;
        Action<string> select=tag=>{
            if(automatic){
                bool plate=tag=="plate5";
                pt=new Point(view.Left+(int)Math.Round(view.Width*(plate?.54:.769)),view.Top+(int)Math.Round(view.Height*(plate?.66:.747)));
                Mouse(page,"OnMouseMove",pt);Until(()=>!Read<bool>(page,"busy"));
                // WinForms reads the physical modifier state even on hidden controls.
                // Never inject a click while Ctrl/Alt would switch to the brush.
                Until(()=>Control.ModifierKeys==Keys.None);ClickPoint(page,pt);
                Console.WriteLine("view="+view+" click="+pt);if(picked.Count!=1)throw new Exception("pick "+tag);
                var rect=Read<Rectangle>(page,"selectedBounds");Console.WriteLine(tag+" "+rect);
                if(plate && (rect.Width<300 || rect.Height>144 || rect.Y<600))throw new Exception("rim bounds");
                return;
            }
            var bits=Convert.FromBase64String(File.ReadAllText(Path.Combine(Environment.GetEnvironmentVariable("RECAST_TEST_MASKS"),tag+".bits")));
            picked.Clear();map.GetType().GetMethod("Candidate").Invoke(map,new object[]{bits,picked,1});picked.Add(1);Call(page,"Sync");
        };
        bool enhanced=Field(page,"castShadow")!=null;
        Action<int,int,string> move=(dx,dy,tag)=>{
            select(tag);
            if(automatic){
                var canvas=Read<PictureBox>(page,"canvas");
                var to=new Point(pt.X+(int)Math.Round(dx*view.Width/(double)size.Width),pt.Y+(int)Math.Round(dy*view.Height/(double)size.Height));
                Until(()=>Control.ModifierKeys==Keys.None);Mouse(page,"OnMouseDown",pt);
                typeof(Control).GetMethod("OnMouseMove",Flags).Invoke(canvas,new object[]{new MouseEventArgs(MouseButtons.Left,1,to.X,to.Y,0)});
                Mouse(page,"OnMouseUp",to);Mouse(page,"OnMouseClick",to);
            }else{
                Call(page,"BeginRepair",false);
                var dst=Read<RectangleF>(page,"dest");dst.Offset(dx/(float)size.Width,dy/(float)size.Height);Field(page,"dest").SetValue(page,dst);
            }
            Until(()=>Read<Bitmap>(page,"backgroundPatch")!=null || !Read<bool>(page,"moving"));
            if(!Read<bool>(page,"moving"))throw new Exception("failed background");
            if(enhanced && (Read<Bitmap>(page,"castShadow")!=null)!=(tag=="plate5"))throw new Exception("shadow classification "+tag);
            if(enhanced && tag=="plate5"){
                using(var test=new Bitmap(1100,1500))using(var g=Graphics.FromImage(test)){
                    Call(page,"PaintMovedObject",g,new Rectangle(160,500,424,173));
                    if(test.GetPixel(350,682).A<30 || test.GetPixel(350,800).A!=0)throw new Exception("shadow scale");
                }
            }
            Call(page,"ConfirmMove");var moved=Read<Bitmap>(page,"editResult");
            if(enhanced && tag=="plate5" && moved.GetPixel(665,2435).A<240)throw new Exception("missing interior");
            if(enhanced && tag=="plate5" && moved.GetPixel(610,2622).A<30)throw new Exception("missing shadow");
            if(enhanced && Read<Bitmap>(page,"castShadow")!=null)throw new Exception("shadow retained");
            if(moved.GetPixel(0,100).A!=0 || Read<Bitmap>(page,"movedBase").GetPixel(0,100).A!=0)throw new Exception("outside");
            Call(page,"KeepEdit");Until(()=>Read<bool>(page,"ready"));map=Read<object>(page,"map");
            Read<Bitmap>(page,"source").Save(Path.Combine(output,tag+".png"));
        };
        move(-449,238,"shrimp");move(160,601,"plate5");
        if(enhanced && automatic){
            using(var prior=new Bitmap(Path.Combine(output,"shrimp.png"))){
                var current=Read<Bitmap>(page,"source");int samples=0;
                for(int y=2080;y<2250;y++)for(int x=515;x<815;x++){
                    var px=prior.GetPixel(x,y);
                    if(px.R<=150 || px.R-px.B<=90)continue;
                    samples++;
                    if(px.ToArgb()!=current.GetPixel(x,y).ToArgb())throw new Exception("previous subject changed");
                }
                if(samples<10000)throw new Exception("insufficient foreground samples");
                Console.WriteLine("PASS: protected pixels "+samples);
            }
        }
        Call(page,"UndoEdit");Until(()=>Read<bool>(page,"ready"));var undo=Read<Bitmap>(page,"source");undo.Save(Path.Combine(output,"undo.png"));
        if(enhanced){map=Read<object>(page,"map");select("plate5");Call(page,"BeginRepair",true);Until(()=>!Read<bool>(page,"moving"));
            if(Read<Bitmap>(page,"editResult").GetPixel(455,2040).A<150 || Read<Bitmap>(page,"castShadow")!=null)throw new Exception("remove");}
        Console.WriteLine("PASS: two edits, transparent patches, undo. Shadow assertions: "+enhanced);
    }
}


