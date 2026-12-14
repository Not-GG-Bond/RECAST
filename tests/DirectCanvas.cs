// Offscreen integration test. All mouse messages target a private hidden child.
using System;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.IO;
using PSAICanvas;
using Map=System.Collections.Generic.Dictionary<string,object>;
partial class StudioPreview {
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,int msg,IntPtr w,IntPtr l);
    static void DirectTest(UserControl page,Bitmap source,string output){
        Directory.CreateDirectory(output);
        var assembly=typeof(FillBar).Assembly;
        var decode=assembly.GetType("PSAICanvas.DocumentView").GetMethod("Decode",BindingFlags.Static|BindingFlags.NonPublic);
        var data=new Map{{"bounds",new object[]{42,94,1905,1391}},{"width",1536},{"height",2752},{"matrix",new object[]{3,0,0,2.99782135076253,-2028,-569.58605664488}}};
        Func<Rectangle> view=()=>Read<Rectangle>(decode.Invoke(null,new object[]{data}),"Image");
        var actual=view();Console.WriteLine("mapped PS photo: "+actual);
        if(actual!=new Rectangle(676,190,512,918))throw new Exception("PS transform");
        data["matrix"]=new object[]{.5,0,0,.5,500,700};if(view()!=new Rectangle(-1000,-1400,3072,5504))throw new Exception("pan zoom");
        data["matrix"]=new object[]{0,1,-1,0,0,0};try{view();throw new Exception("rotation guard");}catch(TargetInvocationException e){if(!(e.InnerException is NotSupportedException))throw;}
        var canvas=Read<PictureBox>(page,"canvas");bool product=source.Width==1536;
        Field(canvas,"Direct").SetValue(canvas,true);
        page.Size=product?new Size(1847,1281):new Size(992,856);
        var image=product?actual:new Rectangle(273,34,446,788);
        Field(page,"document").SetValue(page,image);Call(page,"LayoutCanvas");
        using(var hidden=new Form{ClientSize=page.Size,ShowInTaskbar=false}){
            // The physical pointer cannot enter a hidden HWND. Ignore the OS-generated
            // leave during injection, then exercise leave explicitly below.
            Action<int,MouseEventArgs> route=(msg,e)=>{if(msg!=0x2a3)Call(canvas,"Route",msg,e);};
            var inkType=assembly.GetType("PSAICanvas.DocumentInk");
            using(var ink=(IDisposable)Activator.CreateInstance(inkType,Flags,null,new object[]{hidden.Handle,page.Size,route,new Func<Cursor>(()=>canvas.Cursor)},null)){
                var handle=((NativeWindow)ink).Handle;
                Action<int,Point> send=(msg,p)=>SendMessage(handle,msg,IntPtr.Zero,(IntPtr)(p.Y*65536+p.X));
                Action<string> capture=tag=>{
                    Application.DoEvents();Call(ink,"Present",new Action<Graphics>(g=>Call(page,"PaintInk",g)));
                    var pixels=Read<Bitmap>(ink,"pixels");if(pixels.GetPixel(15,400).A!=1)throw new Exception("opaque outside");
                    using(var shot=new Bitmap(page.Width,page.Height)){
                        using(var g=Graphics.FromImage(shot)){
                            g.Clear(Color.FromArgb(42,42,42));g.DrawImage(source,image);g.DrawImageUnscaled(pixels,0,0);
                            foreach(Control c in canvas.Controls)CaptureControl(c,g);CaptureControl(Read<Panel>(page,"header"),g);
                        }shot.Save(Path.Combine(output,tag+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                };
                var pt=product?new Point(676+112,190+295):new Point(273+203,34+344);
                send(0x200,pt);Until(()=>!Read<bool>(page,"busy"));Console.WriteLine("hot="+Read<int>(page,"hot")+" "+Read<Label>(page,"info").Text);var t=System.Diagnostics.Stopwatch.StartNew();Until(()=>Read<string>(page,"nameHint").Length!=0 || t.ElapsedMilliseconds>2400);
                if(Read<string>(page,"nameHint")!=(product?"筷子":"奶瓶"))throw new Exception("label");
                Console.WriteLine(Read<string>(page,"nameHint"));capture("hover");
                send(0x201,pt);send(0x202,pt);Until(()=>!Read<bool>(page,"busy"));
                if(Read<HashSet<int>>(page,"picked").Count!=1)throw new Exception("pick");capture("lock");
                var quick=Read<Button[]>(page,"quick");var bar=Read<Panel>(page,"header");
                if(!Read<Panel>(page,"editor").Visible || Read<Label>(page,"subjectTitle").Text!=(product?"筷子":"奶瓶"))throw new Exception("inline subject");
                if(bar.Bottom>page.Height || bar.Top<page.Height/2 || Math.Abs(bar.Left*2+bar.Width-page.Width)>1)throw new Exception("bottom bar");
                Read<Button>(page,"moreTools").PerformClick();if(!Read<Button>(page,"detect").Visible || !Read<Button>(page,"get").Visible)throw new Exception("more tools");capture("tools");var full=page.Size;page.Size=new Size(326,304);Call(page,"LayoutCanvas");
                foreach(Control a in bar.Controls)foreach(Control b in bar.Controls)if(a!=b && a.Visible && b.Visible && a.Bounds.IntersectsWith(b.Bounds))throw new Exception("narrow bar overlap: "+a.Text+"/"+b.Text);
                if(Read<Panel>(page,"editor").Bounds.IntersectsWith(bar.Bounds))throw new Exception("narrow editor");
                page.Size=full;Read<Button>(page,"moreTools").PerformClick();Console.WriteLine("PASS: direct object title, expanded tools and narrow canvas");
                Read<TextBox>(page,"instruction").Text=product?"将筷子手柄换成深胡桃木，保留金属筷尖和手指遮挡。":"保留圣诞帽，换成双把手奶瓶。";
                capture("edit");var editor=Read<Panel>(page,"editor");
                if(!editor.Visible || !canvas.ClientRectangle.Contains(editor.Bounds) || editor.Bounds.IntersectsWith(bar.Bounds))throw new Exception("editor");
                Read<Button>(page,"closeEdit").PerformClick();if(!quick[2].Visible)throw new Exception("secondary tools");
                quick[2].PerformClick();Call(page,"Recolor");capture("color");
                if(Read<Bitmap>(page,"editResult")==null)throw new Exception("edit");Read<Button>(page,"discard").PerformClick();
                var dest=new Point(pt.X+80,pt.Y-24);send(0x201,pt);send(0x200,dest);send(0x202,dest);
                Until(()=>!Read<bool>(page,"moving") || Read<Bitmap>(page,"backgroundPatch")!=null);
                if(!Read<bool>(page,"moving"))throw new Exception("move");capture("drag");
                var first=Read<RectangleF>(page,"dest");var rect=(Rectangle)page.GetType().GetMethod("ImageRect",Flags).Invoke(page,new object[]{first});
                var resize=new Point(rect.Left-24,rect.Top-30);send(0x201,rect.Location);send(0x200,resize);send(0x202,resize);
                if(Read<RectangleF>(page,"dest").Width<=first.Width)throw new Exception("scale");capture("scale");
                Read<Button>(page,"discard").PerformClick();Call(ink,"Pause");capture("resume");
                Call(canvas,"Route",0x2a3,null);if(Read<int>(page,"hot")!=0)throw new Exception("leave");
                foreach(var offset in new[]{new Point(-120,60),new Point(96,-48)}){
                    var pan=image;pan.Offset(offset);Field(page,"document").SetValue(page,pan);Call(page,"LayoutCanvas");
                    if((int)page.GetType().GetMethod("At",Flags).Invoke(page,new object[]{new Point(pt.X+offset.X,pt.Y+offset.Y)})==0)throw new Exception("pan hit");
                }
                Field(page,"document").SetValue(page,image);Call(page,"LayoutCanvas");
                // Switch objects before the repair has finished. Keep Photoshop isolated.
                var other=product?new Point(image.X+360,image.Y+364):new Point(image.X+120,image.Y+419);
                var to=new Point(pt.X+(product?-38:56),pt.Y-22);
                send(0x201,pt);send(0x200,to);send(0x202,to);
                if(!Read<bool>(page,"moving"))throw new Exception("first move");
                send(0x201,other);send(0x202,other);
                var edits=Read<System.Collections.IList>(page,"edits");
                Until(()=>!Read<bool>(page,"moving"));
                if(edits.Count!=1)throw new Exception("first draft: "+Read<Label>(page,"info").Text);
                Until(()=>Read<bool>(page,"ready") && !Read<bool>(page,"busy"));
                if(Read<HashSet<int>>(page,"picked").Count!=1 || !Read<Button>(page,"commitEdits").Visible)throw new Exception("second pick: "+Read<Label>(page,"info").Text);
                var firstDraft=Read<string>(page,"originalUrl");var stepOne=(string)Read<Map>(page,"snapshot")["image"];
                if(firstDraft==stepOne)throw new Exception("working image did not change");
                using(var firstImage=(Bitmap)Read<Bitmap>(page,"source").Clone())firstImage.Save(Path.Combine(output,"step1.png"));
                var to2=new Point(other.X+24,other.Y+28);
                send(0x201,other);send(0x200,to2);send(0x202,to2);
                if(!Read<bool>(page,"moving"))throw new Exception("second move");
                Until(()=>Read<Bitmap>(page,"backgroundPatch")!=null || !Read<bool>(page,"moving"));
                Read<Button>(page,"keepEdit").PerformClick();
                if(edits.Count!=2)throw new Exception("second draft: "+Read<Label>(page,"info").Text);
                var order=new List<string>();
                Call(page,"WriteDraftLayers",new Action<string,int,byte[]>((kind,n,bytes)=>{if(bytes!=null)order.Add(kind+n);}));
                if(String.Join(",",order)!="repair1,edit1,repair2,edit2")throw new Exception("import order");
                Until(()=>Read<bool>(page,"ready"));
                Call(page,"ReleaseIdleModel");if(edits.Count!=2 || Read<object>(page,"snapshot")==null)throw new Exception("idle lost draft");
                Read<Button>(page,"undoEdit").PerformClick();
                Read<Bitmap>(page,"source").Save(Path.Combine(output,"undo.png"));
                if(edits.Count!=1 || (string)Read<Map>(page,"snapshot")["image"]!=stepOne)throw new Exception("undo state: "+edits.Count+" / "+Read<Label>(page,"info").Text);
                Console.WriteLine("PASS: two moves, queued click, layer order, idle draft, exact undo");
                Until(()=>Read<bool>(page,"ready"));
                // This fixture has no FillBar HWND. The full host test covers clipping.
                Field(page,"paused").SetValue(page,true);
                Call(page,"FinishImport","已回填到新图层");Call(page,"Sync");
                if(!Read<bool>(page,"stale") || Read<HashSet<int>>(page,"picked").Count!=0 || canvas.Image!=null)
                    throw new Exception("reused committed selection");
                foreach(string field in new[]{"snapshot","map","source","editResult","editPreview","movedBase","sam","overlay","undoLabels"})
                    if(Read<object>(page,field)!=null)throw new Exception("retained "+field);
                if(!Read<Button>(page,"get").Enabled || Read<Panel>(page,"confirmation").Visible || Read<Button>(page,"cloudTab").Visible)
                    throw new Exception("committed controls");
                if(hidden.Visible)throw new Exception("visible test surface");
            }
        }Console.WriteLine("PASS: view mapping, rotation guard, child alpha, hover, selection, inline tools, recolor, drag, resize, resume, committed snapshot retirement");
    }
}
