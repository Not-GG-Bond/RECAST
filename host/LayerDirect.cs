using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PSAICanvas {
public sealed partial class FillBar {
    sealed partial class LayerStudioPage {
        sealed class StudioPicture : PictureBox {
            internal bool Direct;
            protected override void OnPaint(PaintEventArgs e){if(!Direct)base.OnPaint(e);}
            internal void Route(int msg,MouseEventArgs e){
                switch(msg){
                case 0x200:OnMouseMove(e);break;
                case 0x201:case 0x204:OnMouseDown(e);break;
                case 0x202:case 0x205:OnMouseUp(e);if(ClientRectangle.Contains(e.Location))OnMouseClick(e);break;
                case 0x215:OnMouseCaptureChanged(EventArgs.Empty);break;
                case 0x2a3:OnMouseLeave(EventArgs.Empty);break;
                }
            }
        }
        delegate bool Visit(IntPtr hwnd,IntPtr data);
        [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr parent,Visit visitor,IntPtr data);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
        static IntPtr LocateView(IntPtr parent,Rectangle frame){
            IntPtr match=IntPtr.Zero;
            EnumChildWindows(parent,delegate(IntPtr h,IntPtr unused){
                if(!IsWindowVisible(h))return true;
                var name=new System.Text.StringBuilder(80);GetClassName(h,name,80);
                if(name.ToString()!="PSViewC" || PhotoshopPanelHost.ClientScreenBounds(h)!=frame)return true;
                match=h;return false;
            },IntPtr.Zero);return match;
        }
        readonly Timer frameClock=new Timer{Interval=16};
        DocumentInk ink;
        Rectangle viewport,document,frameBounds;
        // Only presentation follows the compositor. The slower PS probe remains
        // in FrameTick and never runs from a frame callback.
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        bool needsPaint,presentPending,clockFallback,paused,reading,escapeDown;
        int frameGeneration;
        bool dirty {get{return needsPaint;} set{needsPaint=value;if(value)SchedulePresentation();}}
        async void SchedulePresentation(){
            if(presentPending || paused || reading || ink==null || clockFallback || !frameClock.Enabled || IsDisposed || !IsHandleCreated)return;
            int generation=frameGeneration;presentPending=true;
            try{
                var watch=System.Diagnostics.Stopwatch.StartNew();
                int result=await System.Threading.Tasks.Task.Run<int>(()=>DwmFlush());
                if(generation!=frameGeneration || IsDisposed)return;
                if(result!=0 || watch.ElapsedMilliseconds<2){clockFallback=true;return;}
                if(!needsPaint || paused || reading || ink==null || !canvas.Direct || !host.studioOpen || stale || !Visible ||
                    host.closing || host.placing || host.capturingReference || host.userHidden || GetForegroundWindow()!=host.photoshop ||
                    !IsWindowEnabled(host.photoshop) || ink.Handle==IntPtr.Zero || !IsWindowVisible(ink.ParentView) ||
                    PhotoshopPanelHost.ClientScreenBounds(ink.ParentView)!=frameBounds)return;
                needsPaint=false;ink.Present(PaintInk);
            }catch(Exception){clockFallback=true;needsPaint=true;}
            finally{presentPending=false;}
            if(needsPaint)SchedulePresentation();
        }
        DateTime checkAfter;
        string pauseReason;
        internal Rectangle Viewport {get{return viewport;}}
        internal void StartDirect(){
            canvas.Direct=true;canvas.AccessibleName="原画布智能编辑";
            paused=true;dirty=true;checkAfter=DateTime.MinValue;escapeDown=GetAsyncKeyState(27)<0;
            frameClock.Tick+=FrameTick;frameClock.Start();
        }
        void StopDirect(){
            frameGeneration++;frameClock.Stop();frameClock.Tick-=FrameTick;paused=true;clockFallback=false;
            if(ink!=null)ink.Dispose();ink=null;document=viewport=Rectangle.Empty;
            pauseReason=null;canvas.Direct=false;
        }
        internal void ClipWidgets(){
            var rects=new List<RectangleF>{header.Bounds};var curves=new List<float>{Px(23)};
            if(!paused && !stale)foreach(Control c in canvas.Controls)if(c.Visible){
                rects.Add(c.Bounds);curves.Add(Px(c==confirmation?20:c is Button?19:18));
            }
            TaskbarCorners.ApplyOwnerSurfaces(host,host.web,rects.ToArray(),curves.ToArray());
        }
        void SuspendInk(string message){
            if(!paused){
                paused=true;if(ink!=null)ink.Pause();
                grip=boxOrigin=null;EndBrush();CancelAim();Highlight(0);ClipWidgets();
            }
            if(message!=null && !running){pauseReason=message;info.Text=message;}
        }
        void InkEvent(int message,MouseEventArgs e){
            if(paused || stale || !host.studioOpen)return;
            if(message==0x20a || message==0x20e){
                SuspendInk(null);checkAfter=DateTime.UtcNow.AddMilliseconds(75);return;
            }
            if(message==0x201 || message==0x204)Focus();
            canvas.Route(message,e);
        }
        void BindDocument(DocumentView view){
            if(view.Frame.Width<Px(342) || view.Frame.Height<Px(320))throw new NotSupportedException("请放大 Photoshop 文档窗口");
            var parent=LocateView(host.photoshop,view.Frame);
            if(parent==IntPtr.Zero)throw new NotSupportedException("请将文档停靠在 Photoshop 主窗口中");
            // Leave native horizontal/vertical scroll bars accessible.
            var extent=new Size(view.Frame.Width-Px(16),view.Frame.Height-Px(16));
            frameBounds=view.Frame;
            if(ink==null || ink.Handle==IntPtr.Zero || ink.ParentView!=parent || ink.Extent!=extent){
                if(ink!=null)ink.Dispose();ink=null;paused=true;
                ink=new DocumentInk(parent,extent,InkEvent,()=>canvas.Cursor);dirty=true;
            }
            if(!dirty && !paused && document==view.Image && viewport.Location==view.Frame.Location)return;
            if(paused || document!=view.Image || viewport.Location!=view.Frame.Location){
                CancelAim();Highlight(0);document=view.Image;viewport=new Rectangle(view.Frame.Location,extent);
                paused=false;host.FitStudio();LayoutCanvas();ClipWidgets();dirty=true;
                if(pauseReason!=null && info.Text==pauseReason)info.Text="移动鼠标选取物体 · Esc 返回";
                pauseReason=null;
                var pt=canvas.PointToClient(Cursor.Position);if(canvas.ClientRectangle.Contains(pt))Aim(pt,false);
            }
        }
        void FrameTick(object sender,EventArgs e){
            if(reading || !host.studioOpen || IsDisposed)return;
            try{
                if(!host.embedded){SuspendInk("请重新停靠 RECAST 后使用画布编辑");return;}
                if(!Visible || host.userHidden || host.closing || host.placing || host.capturingReference ||
                   GetForegroundWindow()!=host.photoshop || !IsWindowEnabled(host.photoshop) || IsIconic(host.photoshop)){
                    SuspendInk(null);checkAfter=DateTime.MinValue;return;
                }
                bool esc=GetAsyncKeyState(27)<0;
                if(esc && !escapeDown && !ContainsFocus){escapeDown=true;var m=new Message();ProcessCmdKey(ref m,Keys.Escape);return;}
                escapeDown=esc;
                if(stale || snapshot==null){SuspendInk(null);return;}
                if(!instruction.Focused && !hex.Focused && !prompt.Focused && (GetAsyncKeyState(32)<0 || GetAsyncKeyState(4)<0)){
                    SuspendInk(null);checkAfter=DateTime.UtcNow.AddMilliseconds(45);return;
                }
                if(ink!=null && !paused && (ink.Handle==IntPtr.Zero || !IsWindowVisible(ink.ParentView) || PhotoshopPanelHost.ClientScreenBounds(ink.ParentView)!=frameBounds)){
                    SuspendInk(null);checkAfter=DateTime.MinValue;
                }
                if(DateTime.UtcNow>=checkAfter && !PhotoshopScriptGate.Executing && GetAsyncKeyState(1)>=0 && GetAsyncKeyState(2)>=0){
                    reading=true;
                    try{
                        var current=snapshot;
                        var view=FillCapture.ReadDocumentView((Map)current["meta"]);
                        if(IsDisposed || !host.studioOpen || !canvas.Direct)return;
                        if(current!=snapshot || stale || GetForegroundWindow()!=host.photoshop){SuspendInk(null);return;}
                        BindDocument(view);
                    }finally{reading=false;checkAfter=DateTime.UtcNow.AddMilliseconds(paused?700:360);}
                }
                if(!paused && dirty && ink!=null){
                    if(clockFallback){dirty=false;ink.Present(PaintInk);}
                    else SchedulePresentation();
                }
            }catch(NotSupportedException ex){SuspendInk(ex.Message);}
            catch(PhotoshopBusyException){SuspendInk(null);}
            catch(Exception ex){SuspendInk("画布已暂停 · "+ex.Message);checkAfter=DateTime.UtcNow.AddMilliseconds(900);}
        }
        void PaintInk(Graphics g){
            var v=View();if(v.Width<1 || v.Height<1 || stale)return;
            if(draftInk!=null)g.DrawImage(draftInk,v);
            if(editResult!=null){if(movedBase!=null)g.DrawImage(movedBase,v);g.DrawImage(editResult,v);}
            else if(composite!=null && canvas.Image==composite){
                using(var brush=new HatchBrush(HatchStyle.LargeCheckerBoard,Color.LightGray,Color.White))g.FillRectangle(brush,v);
                g.DrawImage(composite,v);
            }
            DrawInteraction(g);
        }
        Rectangle hotBounds;
        readonly System.Diagnostics.Stopwatch fade=new System.Diagnostics.Stopwatch();
        void DrawInteraction(Graphics g){
            if(!moving && editResult==null && !stale && !running && !sampleColor && map!=null){
                if(overlay!=null)g.DrawImage(overlay,View());
                if(!brushing && !draggingBox && files.Length==0){
                    if(hot>0)DrawFrame(g,hotBounds,false);
                    if(picked.Count>0)DrawFrame(g,selectedBounds,true);
                }
            }
            DrawObjectHints(g);DrawHandles(g);
        }
        Rectangle GridRect(Rectangle b){
            return ImageRect(new RectangleF((float)b.X/map.w,(float)b.Y/map.h,(float)b.Width/map.w,(float)b.Height/map.h));
        }
        void DrawFrame(Graphics g,Rectangle bounds,bool locked){
            if(bounds.Width<=0 || bounds.Height<=0)return;
            var r=GridRect(bounds);if(!locked)r.Inflate(Px(3),Px(3));
            if(r.Width<=0 || r.Height<=0 || !r.IntersectsWith(canvas.ClientRectangle))return;
            double opacity=locked || !canvas.Direct || !fade.IsRunning?1:Math.Min(1,.32+fade.ElapsedMilliseconds/120.0);
            if(opacity<1)dirty=true;
            var save=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var path=Round(r,Math.Min(Px(15),Math.Min(r.Width,r.Height)/4)))
            using(var fill=new SolidBrush(Color.FromArgb(locked?37:(int)(27*opacity),255,255,255)))
            using(var shade=new Pen(Color.FromArgb((int)(58*opacity),0,0,0),Px(3)))
            using(var stroke=new Pen(Color.FromArgb(locked?239:(int)(182*opacity),255,255,255),locked?1.6f:1.1f)){
                g.FillPath(fill,path);g.DrawPath(shade,path);g.DrawPath(stroke,path);
            }g.Restore(save);
        }
    }
}
}
