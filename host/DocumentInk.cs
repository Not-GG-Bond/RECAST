using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PSAICanvas {
internal sealed class DocumentView {
    internal Rectangle Frame,Image;
    internal static DocumentView Decode(Map data){
        var b=Array.ConvertAll(Json.Array(data,"bounds"),x=>Convert.ToDouble(x));
        var m=Array.ConvertAll(Json.Array(data,"matrix"),x=>Convert.ToDouble(x));
        if(b.Length!=4 || m.Length!=6 || Array.Exists(m,x=>Double.IsNaN(x)||Double.IsInfinity(x)))throw new FormatException();
        // Photoshop maps local viewport pixels to document pixels. Round endpoints
        // independently: the two axes can differ slightly at fractional zoom.
        if(Math.Abs(m[1])>1e-6 || Math.Abs(m[2])>1e-6 || m[0]<=0 || m[3]<=0)
            throw new NotSupportedException("请先将画布视图旋转角度恢复为 0°，随后自动继续");
        var frame=Rectangle.FromLTRB(Convert.ToInt32(b[0]),Convert.ToInt32(b[1]),Convert.ToInt32(b[2]),Convert.ToInt32(b[3]));
        var image=Rectangle.FromLTRB(Convert.ToInt32(-m[4]/m[0]),Convert.ToInt32(-m[5]/m[3]),
            Convert.ToInt32((Convert.ToDouble(data["width"])-m[4])/m[0]),Convert.ToInt32((Convert.ToDouble(data["height"])-m[5])/m[3]));
        if(frame.Width<1 || frame.Height<1 || image.Width<1 || image.Height<1 || image.Width>1000000 || image.Height>1000000)throw new FormatException();
        return new DocumentView{Frame=frame,Image=image};
    }
}
public static partial class FillCapture {
    internal static DocumentView ReadDocumentView(Map meta){
        var data=Run("var t="+Json.Encode(meta)+";"+CheckStudioTarget+@"
function sid(k){return stringIDToTypeID(k);}
function prop(k){var ref=new ActionReference();ref.putProperty(sid('property'),sid(k));ref.putIdentifier(sid('document'),d.id);return executeActionGet(ref);}
function num(v,k){try{return v.getDouble(sid(k));}catch(e){return v.getUnitDoubleValue(sid(k));}}
var bounds=prop('viewInfo').getObjectValue(sid('viewInfo')).getObjectValue(sid('activeView')).getObjectValue(sid('globalBounds'));
var a=prop('viewTransform').getList(sid('viewTransform')),matrix=[];
for(var i=0;i<a.count;i++)matrix.push(a.getDouble(i));
return {width:t.docWidth,height:t.docHeight,matrix:matrix,bounds:[num(bounds,'left'),num(bounds,'top'),num(bounds,'right'),num(bounds,'bottom')]};");
        return DocumentView.Decode((Map)data);
    }
}
// This HWND only exists inside the active PSViewC. No desktop popup or image copy.
internal sealed class DocumentInk : NativeWindow, IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct Dib { public int size,width,height; public short planes,bits; public int compression,length,x,y,used,important; }
    [StructLayout(LayoutKind.Sequential)] struct Tracking { public int size,flags;public IntPtr window;public int time; }
    [DllImport("user32.dll")]static extern bool TrackMouseEvent(ref Tracking data);
    [DllImport("user32.dll")]static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr screen,IntPtr dest,ref Size size,IntPtr dc,ref Point origin,int key,ref int blend,int flags);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int cmd);
    [DllImport("user32.dll")]static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32.dll")]static extern bool ReleaseCapture();
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr h);
    [DllImport("gdi32.dll")]static extern IntPtr CreateDIBSection(IntPtr dc,ref Dib header,int usage,out IntPtr bits,IntPtr section,int offset);
    [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    internal readonly IntPtr ParentView;
    internal readonly Size Extent;
    readonly Action<int,MouseEventArgs> route;
    readonly Func<Cursor> cursor;
    IntPtr dc,dib,original;
    Bitmap pixels;
    bool tracking,shown;
    MouseButtons pressed;
    internal DocumentInk(IntPtr parent,Size size,Action<int,MouseEventArgs> input,Func<Cursor> pointer){
        if(parent==IntPtr.Zero || size.Width<=0 || size.Height<=0 || (long)size.Width*size.Height>36000000)throw new ArgumentException();
        ParentView=parent;Extent=size;route=input;cursor=pointer;
        try{
            var header=new Dib{size=40,width=size.Width,height=-size.Height,planes=1,bits=32};IntPtr data;
            dc=CreateCompatibleDC(IntPtr.Zero);dib=CreateDIBSection(dc,ref header,0,out data,IntPtr.Zero,0);
            if(dc==IntPtr.Zero || dib==IntPtr.Zero || data==IntPtr.Zero)throw new Win32Exception();
            original=SelectObject(dc,dib);pixels=new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,data);
            CreateHandle(new CreateParams{Caption="RECAST Canvas",Parent=parent,Style=0x44000000,ExStyle=0x08080000,Width=size.Width,Height=size.Height});
        }catch{Dispose();throw;}
    }
    internal void Present(Action<Graphics> draw){
        // A single alpha unit keeps blank pixels hit-testable without obscuring Photoshop.
        using(var g=Graphics.FromImage(pixels)){g.Clear(Color.FromArgb(1,0,0,0));draw(g);}
        var size=Extent;var origin=Point.Empty;int blend=0x01ff0000;
        if(!UpdateLayeredWindow(Handle,IntPtr.Zero,IntPtr.Zero,ref size,dc,ref origin,0,ref blend,2))throw new Win32Exception();
        if(!shown){if(!SetWindowPos(Handle,IntPtr.Zero,0,0,size.Width,size.Height,0x0050))throw new Win32Exception();shown=true;}
    }
    internal void Pause(){if(shown && Handle!=IntPtr.Zero)ShowWindow(Handle,0);shown=false;}
    protected override void WndProc(ref Message m){
        int msg=m.Msg;long pos=m.LParam.ToInt64();var pt=new Point((short)pos,(short)(pos>>16));
        switch(msg){
        case 0x21:m.Result=(IntPtr)3;return;
        case 0x20:Cursor.Current=cursor();m.Result=(IntPtr)1;return;
        case 0x20a:case 0x20e:
            route(msg,null);PostMessage(ParentView,msg,m.WParam,m.LParam);return;
        case 0x200:
            if(!tracking){var t=new Tracking{size=Marshal.SizeOf(typeof(Tracking)),flags=2,window=Handle};tracking=TrackMouseEvent(ref t);}
            route(msg,new MouseEventArgs(pressed,0,pt.X,pt.Y,0));Cursor.Current=cursor();return;
        case 0x201:case 0x204:
            pressed=msg==0x201?MouseButtons.Left:MouseButtons.Right;SetCapture(Handle);
            route(msg,new MouseEventArgs(pressed,1,pt.X,pt.Y,0));return;
        case 0x202:case 0x205:
            if(pressed==MouseButtons.None)return;
            var args=new MouseEventArgs(pressed,1,pt.X,pt.Y,0);pressed=MouseButtons.None;
            route(msg,args);ReleaseCapture();return;
        case 0x215:pressed=MouseButtons.None;route(msg,null);return;
        case 0x2a3:tracking=false;route(msg,null);return;
        }
        base.WndProc(ref m);
    }
    public void Dispose(){
        if(Handle!=IntPtr.Zero)DestroyHandle();if(pixels!=null)pixels.Dispose();pixels=null;
        if(original!=IntPtr.Zero)SelectObject(dc,original);if(dib!=IntPtr.Zero)DeleteObject(dib);if(dc!=IntPtr.Zero)DeleteDC(dc);
        dc=dib=original=IntPtr.Zero;
    }
}
}
