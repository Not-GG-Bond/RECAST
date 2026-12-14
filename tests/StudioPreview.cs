// Offscreen only. The inert host has no WebView, Photoshop, API or settings.
using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;
using System.Collections.Generic;
using PSAICanvas;
partial class StudioPreview {
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static FieldInfo Field(object o,string name){return o.GetType().GetField(name,Flags);}
    static T Read<T>(object o,string name){return (T)Field(o,name).GetValue(o);}
    static void Call(object page,string name,params object[] args){page.GetType().GetMethod(name,Flags).Invoke(page,args);}
    static void Until(Func<bool> done){var clock=Stopwatch.StartNew();while(!done()){
        Application.DoEvents();System.Threading.Thread.Sleep(5);
        if(clock.ElapsedMilliseconds>30000)throw new Exception("timeout");
    }}
    [STAThread] static void Main(string[] args){
        Application.EnableVisualStyles();Control.CheckForIllegalCrossThreadCalls=true;
        using(var context=new ApplicationContext()){
            EventHandler start=null;
            start=delegate{
                Application.Idle-=start;
                try{Run(args);}catch(Exception e){Console.Error.WriteLine(e.ToString());Environment.ExitCode=1;}
                finally{context.ExitThread();}
            };
            Application.Idle+=start;
            Application.Run(context);
        }
    }
    static void Run(string[] args){
        var host=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));
        GC.SuppressFinalize(host);Field(host,"folder").SetValue(host,args[0]);
        var type=typeof(FillBar).GetNestedType("LayerStudioPage",BindingFlags.NonPublic);
        using(var page=(UserControl)Activator.CreateInstance(type,new object[]{host})){
            page.Size=new Size(1040,710);page.CreateControl();page.PerformLayout();
            Bitmap image;using(var original=Image.FromFile(args[1]))image=new Bitmap(original);Field(page,"source").SetValue(page,image);
            Field(page,"snapshot").SetValue(page,new Dictionary<string,object>{{"image","data:image/png;base64,"+Convert.ToBase64String(File.ReadAllBytes(args[1]))}});
            page.Width=(int)type.GetMethod("FrameWidth",Flags).Invoke(page,new object[]{1040,page.Height});
            Call(page,"SetFiles",(object)null);
            Until(()=>Read<bool>(page,"ready") || Read<object>(page,"sam")==null);
            if(!Read<bool>(page,"ready"))throw new Exception(Read<Label>(page,"info").Text);
#if DIRECT_TEST
            if(args.Length==3){DirectTest(page,image,args[2]);return;}
#endif
            var view=(Rectangle)type.GetMethod("View",Flags).Invoke(page,null);
            if(args.Length==4 && args[3]=="--product"){
                Product(page,image,view,args[2]);return;
            }
            if(image.Width==297 && image.Height==525){
            if(File.Exists(Path.Combine(args[0],"sam-v1","objects-v1","names.npz"))){
                Action<int,int,string,string> check=(x,y,name,tag)=>{
                    var pt=new Point(view.X+(int)Math.Round(view.Width*x/297.0),view.Y+(int)Math.Round(view.Height*y/525.0));
                    Mouse(page,"OnMouseLeave",pt);Mouse(page,"OnMouseMove",pt);Until(()=>!Read<bool>(page,"busy"));
                    var watch=Stopwatch.StartNew();Until(()=>Read<string>(page,"nameHint").Length!=0 || watch.ElapsedMilliseconds>2500);
                    var actual=Read<string>(page,"nameHint");Console.WriteLine(tag+" label: "+actual+" "+watch.ElapsedMilliseconds+" ms");
                    ScreenShot(page,args[2]+"-"+tag+".png");
                    if(actual!=name)throw new Exception("unexpected label: "+tag);
                };
                check(135,248,"奶瓶","body");check(80,279,"小熊","bear");check(160,437,"礼盒","gift");check(108,79,"文字","text-gap");check(105,79,"文字","text");check(179,74,"文字","title");
                Mouse(page,"OnMouseLeave",Point.Empty);
            }
            var bottle=new Point(view.X+view.Width*143/320,view.Y+view.Height*237/570);
            Mouse(page,"OnMouseMove",bottle);Until(()=>!Read<bool>(page,"busy"));
            if(Read<int>(page,"hot")==0)throw new Exception("poster hover");
            var body=new Point(view.X+view.Width*135/297,view.Y+view.Height*248/525);
            if((int)type.GetMethod("At",Flags).Invoke(page,new object[]{body})!=Read<int>(page,"hot"))throw new Exception("only cap");
            var wait=Stopwatch.StartNew();Until(()=>Read<string>(page,"nameHint").Length>0 || wait.ElapsedMilliseconds>2400);
            if(File.Exists(Path.Combine(args[0],"sam-v1","objects-v1","names.npz")) && Read<string>(page,"nameHint")!="奶瓶")throw new Exception("bottle label");
            Console.WriteLine("bottle: "+Read<string>(page,"nameHint"));
            ScreenShot(page,args[2]+"-hover.png");
            ClickPoint(page,bottle);
            if(File.Exists(Path.Combine(args[0],"sam-v1","objects-v1","lama.onnx"))){
                ScreenShot(page,args[2]+"-picked.png");
                var canvas=Read<PictureBox>(page,"canvas");
                Action<Point,Point> drag=(a,b)=>{
                    Mouse(page,"OnMouseDown",a);
                    typeof(Control).GetMethod("OnMouseMove",Flags).Invoke(canvas,new object[]{new MouseEventArgs(MouseButtons.Left,1,b.X,b.Y,0)});
                    Mouse(page,"OnMouseUp",b);Mouse(page,"OnMouseClick",b);
                };
                drag(bottle,new Point(bottle.X+22,bottle.Y-5));Read<Button>(page,"discard").PerformClick();
                if(Read<bool>(page,"moving") || canvas.Image!=image)throw new Exception("cancel during repair");
                drag(bottle,new Point(bottle.X+63,bottle.Y-12));
                Until(()=>Read<Bitmap>(page,"backgroundPatch")!=null || !Read<bool>(page,"moving"));
                if(!Read<bool>(page,"moving"))throw new Exception("move "+Read<Label>(page,"info").Text);
                ScreenShot(page,args[2]+"-move.png");
                var first=Read<RectangleF>(page,"dest");
                var rect=(Rectangle)type.GetMethod("ImageRect",Flags).Invoke(page,new object[]{first});
                drag(rect.Location,new Point(rect.Left-14,rect.Top-23));
                if(Read<RectangleF>(page,"dest").Width<=first.Width)throw new Exception("scale");
                ScreenShot(page,args[2]+"-scale.png");Read<Button>(page,"placeEdit").PerformClick();
                if(Read<Bitmap>(page,"movedBase")==null || Read<Bitmap>(page,"editResult")==null)throw new Exception("patches");
                ScreenShot(page,args[2]+"-moved.png");Read<Button>(page,"discard").PerformClick();
                if(canvas.Image!=image || Read<Bitmap>(page,"movedBase")!=null)throw new Exception("move restore");
                Read<Button[]>(page,"quick")[3].PerformClick();Until(()=>!Read<bool>(page,"moving"));
                if(Read<Bitmap>(page,"editResult")==null)throw new Exception("remove");
                ScreenShot(page,args[2]+"-removed.png");Read<Button>(page,"discard").PerformClick();
                Console.WriteLine("PASS: drag, handle scale, fill, independent layers, discard, remove");
            }
            Read<Button[]>(page,"quick")[0].PerformClick();
            Read<TextBox>(page,"instruction").Text="保留圣诞帽，把奶瓶换成双把手款。";
            ScreenShot(page,args[2]+"-edit.png");
            using(var stream=new MemoryStream())using(var sample=image.Clone(new Rectangle(69,295,60,62),image.PixelFormat)){
                sample.Save(stream,System.Drawing.Imaging.ImageFormat.Png);Call(page,"SetReference",stream.ToArray());
            }
            if(!Read<PictureBox>(page,"thumbnail").Visible || Read<Button>(page,"attach").Visible)throw new Exception("reference");
            ScreenShot(page,args[2]+"-reference.png");
            using(var exact=(Bitmap)type.GetMethod("EditMask",Flags).Invoke(page,new object[]{false}))
            using(var wide=(Bitmap)type.GetMethod("EditMask",Flags).Invoke(page,new object[]{true})){
                if(!Read<bool>(page,"wider") || wide.GetPixel(0,0).A!=0 || wide.GetPixel(108,246).A==0 || exact.GetPixel(108,246).A!=0)throw new Exception("reference extent");
            }
            Read<Button>(page,"extent").PerformClick();if(Read<bool>(page,"wider"))throw new Exception("tight extent");
            Call(page,"ClearReference");
            if(Read<string>(page,"referenceUrl")!=null || !Read<Button>(page,"attach").Visible)throw new Exception("remove reference");
            Call(page,"ClearSelection");
            }
            var p=new Point(view.X+view.Width*60/320,view.Y+view.Height*173/573);
            var q=new Point(view.X+view.Width*185/320,view.Y+view.Height*328/573);
            Call(page,"Aim",p,false,false,true,false);Until(()=>!Read<bool>(page,"busy"));
            var picked=Read<HashSet<int>>(page,"picked");if(picked.Count!=1)throw new Exception("click before hover");
            Call(page,"Aim",q,true,true,false,false);Until(()=>!Read<bool>(page,"busy"));
            var id=Read<int>(page,"hot");if(id<1)throw new Exception("detail");Call(page,"Pick",id,true);
            if(picked.Count!=2)throw new Exception("shift append");
            var map=Read<object>(page,"map");
            using(var result=(Bitmap)map.GetType().GetMethod("Mask").Invoke(map,new object[]{picked,0,image})){
                if(result.Size!=image.Size || result.GetPixel(0,0).A!=0)throw new Exception("cutout");
            }
            using(var strip=new Bitmap(2048,8)){
                using(var g=Graphics.FromImage(strip))g.Clear(Color.FromArgb(128,200,90,50));
                var grid=Activator.CreateInstance(map.GetType(),new object[]{strip.Size});
                var bits=new byte[512];for(int y=0;y<4;y++)for(int i=0;i<64;i++)bits[y*128+i]=255;
                Call(grid,"Candidate",bits,new HashSet<int>(),1);
                using(var mask=(Bitmap)grid.GetType().GetMethod("Mask").Invoke(grid,new object[]{new HashSet<int>{1},0,strip})){
                    if(mask.GetPixel(0,0).A!=128 || mask.GetPixel(1023,4).A!=96 || mask.GetPixel(1024,4).A!=32 || mask.GetPixel(2047,7).A!=0 || strip.GetPixel(2047,7).A!=128)throw new Exception("edge alpha");
                }
            }
            page.PerformLayout();Application.DoEvents();
            using(var screen=new Bitmap(page.Width,page.Height)){page.DrawToBitmap(screen,page.ClientRectangle);screen.Save(args[2],System.Drawing.Imaging.ImageFormat.Png);}
            var start=new Point(view.X+20,view.Y+16);var end=new Point(view.X+90,view.Y+16);
            var mid=new Point(view.X+55,view.Y+16);
            Func<int> hit=()=>(int)type.GetMethod("At",Flags).Invoke(page,new object[]{mid});
            Call(page,"BeginBrush",start,false);Call(page,"BrushTo",end);Call(page,"EndBrush");
            if(picked.Count!=3 || hit()==0)throw new Exception("paint gap");
            Call(page,"BeginBrush",mid,true);Call(page,"EndBrush");
            if(hit()!=0)throw new Exception("brush erase");
            Call(page,"UndoSelection");if(hit()==0)throw new Exception("undo erase");
            Call(page,"ClearSelection");Call(page,"UndoSelection");
            if(picked.Count!=3 || hit()==0)throw new Exception("undo clear");
            Call(page,"Pick",hit(),false);if(picked.Count!=2 || hit()!=0)throw new Exception("remove brush stroke");
            Call(page,"LeavePage");Call(page,"ReleaseIdleModel");
            if(Read<object>(page,"sam")!=null || Read<Bitmap>(page,"source")==null || picked.Count!=2)throw new Exception("idle selection");
            Call(page,"StartSam");Until(()=>Read<bool>(page,"ready"));
            if(picked.Count!=2)throw new Exception("lost picks on resume");
            Call(page,"ClearSelection");if(picked.Count!=0)throw new Exception("clear");
            if(args.Length>3){
                var files=Directory.GetFiles(args[3],"0*.*");Array.Sort(files);
                var preview=type.GetNestedType("LayerPreview",BindingFlags.NonPublic);
                var options=new object[]{args[3],image.Size,image.Size,new System.Threading.CancellationToken(true)};
                try{Activator.CreateInstance(preview,options);throw new Exception("cancel ignored");}
                catch(TargetInvocationException ex){if(!(ex.InnerException is OperationCanceledException))throw;}
                options[3]=System.Threading.CancellationToken.None;
                using(var stage=(IDisposable)Activator.CreateInstance(preview,options))Call(page,"SetFiles",stage);
                Call(page,"LeavePage");Call(page,"ReleaseIdleModel");
                if(Read<Bitmap>(page,"composite")==null || Read<CheckedListBox>(page,"layers").CheckedItems.Count!=files.Length)throw new Exception("preview");
                var toggle=Read<Button>(page,"cloudTab");toggle.PerformClick();
                if(Read<Panel>(page,"layerSheet").Visible)throw new Exception("result collapse");
                toggle.PerformClick();if(!Read<Panel>(page,"layerSheet").Visible)throw new Exception("result resume");
                ScreenShot(page,args[2]+"-layers.png");
                var list=Read<CheckedListBox>(page,"layers");list.SetItemChecked(files.Length-1,false);Application.DoEvents();
                if(Read<Bitmap>(page,"composite").GetPixel(0,0).A!=0)throw new Exception("unchecked background");
            }else{
                Call(page,"LeavePage");Call(page,"ReleaseIdleModel");
                if(Read<object>(page,"sam")!=null || Read<Bitmap>(page,"source")!=null || Read<object>(page,"snapshot")!=null)throw new Exception("idle release");
            }
        }
        Console.WriteLine("PASS: SAM, click, detail, shift, brush, erase, undo, edge alpha, idle/resume, clear, dispose, "+(args.Length>3?"cancel + layer toggle":"idle release"));
    }
    static void Mouse(UserControl page,string method,Point pt){
        var canvas=Read<PictureBox>(page,"canvas");
        typeof(Control).GetMethod(method,Flags).Invoke(canvas,new object[]{new MouseEventArgs(method=="OnMouseMove"?MouseButtons.None:MouseButtons.Left,1,pt.X,pt.Y,0)});
    }
    static void ClickPoint(UserControl page,Point pt){
        Mouse(page,"OnMouseDown",pt);Mouse(page,"OnMouseUp",pt);Mouse(page,"OnMouseClick",pt);Until(()=>!Read<bool>(page,"busy"));
    }
    // DrawToBitmap flattens child window regions into rectangles. Clip each
    // HWND to its real Region so offscreen captures preserve native corners.
    static void CaptureControl(Control control,Graphics g){
        if(!control.Visible || control.Width<=0 || control.Height<=0)return;
        var state=g.Save();g.TranslateTransform(control.Left,control.Top);
        if(control.Region!=null)g.SetClip(control.Region,System.Drawing.Drawing2D.CombineMode.Intersect);
        using(var im=new Bitmap(control.Width,control.Height)){
            if(control is PictureBox || control is Panel || control is UserControl){
                using(var local=Graphics.FromImage(im)){
                    local.Clear(control.BackColor);
                    using(var ev=new PaintEventArgs(local,control.ClientRectangle))
                        control.GetType().GetMethod("OnPaint",Flags).Invoke(control,new object[]{ev});
                    for(int i=control.Controls.Count-1;i>=0;i--)CaptureControl(control.Controls[i],local);
                }
            }else control.DrawToBitmap(im,control.ClientRectangle);
            g.DrawImageUnscaled(im,0,0);
        }
        g.Restore(state);
    }
    static void ScreenShot(UserControl page,string path){
        page.PerformLayout();Application.DoEvents();using(var capture=new Bitmap(page.Width,page.Height)){
            using(var g=Graphics.FromImage(capture))CaptureControl(page,g);
            capture.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    // Fixture: portrait photo of two diners holding chopsticks, 1536 x 2752.
    static void Product(UserControl page,Bitmap image,Rectangle view,string output){
        Directory.CreateDirectory(output);
        image.Save(Path.Combine(output,"source.png"),System.Drawing.Imaging.ImageFormat.Png);
        var type=page.GetType();var picked=Read<HashSet<int>>(page,"picked");
        Func<int,int,Point> at=(x,y)=>new Point(view.X+(int)Math.Round(x*view.Width/1143.0),view.Y+(int)Math.Round(y*view.Height/2048.0));
        Func<Point,int> hit=p=>(int)type.GetMethod("At",Flags).Invoke(page,new object[]{p});
        Action<string> screen=name=>ScreenShot(page,Path.Combine(output,name+".png"));
        Action<Point> aim=p=>{Call(page,"Aim",p,false,false,false,false);Until(()=>!Read<bool>(page,"busy"));};
        var front=new[]{at(249,657),at(487,945),at(656,1161),at(802,1375)};
        var back=new[]{at(804,813),at(948,1120)};
        var avoid=new[]{at(383,871),at(790,932),at(831,1545),at(386,1395),at(100,1194)};
        var quick=Read<Button[]>(page,"quick");var sheet=Read<Button>(page,"cloudTab");
        if(quick[0].Visible || Read<Panel>(page,"layerSheet").Visible)throw new Exception("canvas clutter");
        screen("idle");sheet.PerformClick();
        Mouse(page,"OnMouseMove",front[0]);Until(()=>!Read<bool>(page,"busy"));
        if(Read<int>(page,"hot")==0 || !Read<Panel>(page,"layerSheet").Visible)throw new Exception("hover with sheet");
        sheet.PerformClick();Mouse(page,"OnMouseMove",front[0]);Until(()=>!Read<bool>(page,"busy"));
        var timer=Stopwatch.StartNew();Until(()=>Read<string>(page,"nameHint").Length!=0 || timer.ElapsedMilliseconds>2000);
        Console.WriteLine("front: "+Read<string>(page,"nameHint"));screen("hover");
        ClickPoint(page,front[0]);if(picked.Count!=1 || !quick[0].Visible)throw new Exception("click");
        quick[0].PerformClick();var text=Read<TextBox>(page,"instruction");text.Text="把筷子手柄换成深胡桃木，保留金属筷尖和手指遮挡。";
        if(!text.Visible)throw new Exception("editor");screen("edit");
        foreach(int height in new[]{520,630,710}){
            page.Height=height;Application.DoEvents();var canvas=Read<PictureBox>(page,"canvas");var editor=Read<Panel>(page,"editor");
            if(!canvas.ClientRectangle.Contains(editor.Bounds) || quick[0].Bounds.IntersectsWith(editor.Bounds))throw new Exception("clipped editor");
        }
        sheet.PerformClick();screen("sheet");sheet.PerformClick();
        if(picked.Count!=1 || !quick[0].Visible || text.Text.Length==0)throw new Exception("lost selection or draft");
        quick[2].PerformClick();screen("color");if(!Read<TextBox>(page,"hex").Visible || text.Visible)throw new Exception("palette");
        Call(page,"ClearSelection");Console.WriteLine("PASS: layer sheet hover, click, edit, resize, preserve selection and draft, palette");
        foreach(var group in new[]{front,back}){
            aim(group[0]);int id=Read<int>(page,"hot");
            if(id==0)throw new Exception("no mask "+group[0]);
            foreach(var p in group){aim(p);if(hit(p)!=id)throw new Exception("mask changed "+p);}
            foreach(var p in avoid)if(hit(p)==id)throw new Exception("leak "+p);
            foreach(var p in group==front?back:front)if(hit(p)==id)throw new Exception("wrong pair");
            Call(page,"Pick",id,false);string label=group==front?"front":"back";screen(label);
            Call(page,"Recolor");var result=Read<Bitmap>(page,"editResult");var preview=Read<Bitmap>(page,"editPreview");
            if(result==null || result.Size!=image.Size || preview==null)throw new Exception("preview");
            if(group==back && image.Width==1536 && image.Height==2752){
                // Full-resolution controls around the occluding fingertip and the opening between shafts.
                foreach(var p in new[]{new Point(1166,1334),new Point(1166,1341),new Point(1252,1480),new Point(1268,1516),new Point(1281,1545)})
                    if(result.GetPixel(p.X,p.Y).A>15)throw new Exception("edge spill "+p);
                foreach(var p in new[]{new Point(1245,1516),new Point(1284,1516)})
                    if(result.GetPixel(p.X,p.Y).A<192)throw new Exception("missing shaft "+p);
            }
            result.Save(Path.Combine(output,label+"-patch.png"),System.Drawing.Imaging.ImageFormat.Png);
            preview.Save(Path.Combine(output,label+"-preview.png"),System.Drawing.Imaging.ImageFormat.Png);
            screen(label+"-confirm");Call(page,"DropPreview");Call(page,"Sync");Call(page,"ClearSelection");
            Console.WriteLine("PASS: "+label+" same mask, no cross-pair or control hits, recolor, discard");
        }
        Field(page,"boxOrigin").SetValue(page,at(688,1330));Call(page,"MoveBox",at(945,1585));Call(page,"FinishBox",at(945,1585));
        Until(()=>!Read<bool>(page,"busy"));screen("box");
        if(picked.Count!=1 || !picked.Contains(hit(at(831,1545))) || picked.Contains(hit(at(383,871))))throw new Exception("box miss");
        Console.WriteLine("PASS: box shrimp");
    }
}
