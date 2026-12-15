using System;
using System.Drawing;
namespace PSAICanvas {
public static class TaskbarSizing {
    public const int DefaultWidth=900,MinimumWidth=460,MaximumWidth=2560;
    public const int DefaultHeight=264,MinimumHeight=170,MaximumHeight=900;
    public const int PopupViewportExtraHeight=360;
    public sealed class PopupViewportGeometry {
        public int TopExtension { get; private set; }
        public int BottomExtension { get; private set; }
        public int Height { get { return TopExtension+BottomExtension; } }
        public PopupViewportGeometry(int top,int bottom){TopExtension=top;BottomExtension=bottom;}
    }
    public static Size RestingSize(int dpi){return RestingSize(dpi,0);}
    public static Size RestingSize(int dpi,int rows){double scale=Math.Max(96,dpi)/96.0;return new Size((int)Math.Round(500*scale),(int)Math.Round((40+(rows>0?38:0)+(rows>1?34:0))*scale));}
    public static Point RestingShift(Size normal,Size resting){return new Point((normal.Width-resting.Width)/2,normal.Height-resting.Height);}
    public static int Width(int requested,int available=MaximumWidth){return Math.Max(MinimumWidth,Math.Min(requested,Math.Min(MaximumWidth,Math.Max(MinimumWidth,available))));}
    public static int Height(int requested,int available=MaximumHeight){return Math.Max(MinimumHeight,Math.Min(requested,Math.Min(MaximumHeight,Math.Max(MinimumHeight,available))));}
    public static Size Expanded(int width,int height,int availableWidth,int availableHeight){return new Size(Width(Math.Max(width,820),availableWidth),Height(Math.Max(height,620),availableHeight));}
    public static int PopupViewportHeight(int contentHeight,int availableHeight){
        int available=Math.Max(contentHeight,Math.Max(MinimumHeight,Math.Min(MaximumHeight,availableHeight)));
        return Height(Math.Min(available,contentHeight+PopupViewportExtraHeight),available);
    }
    public static int PopupOffset(int offsetY,int oldHeight,int newHeight,bool wasResting){return wasResting?offsetY:offsetY-(newHeight-oldHeight);}
    // Returns the signed offset applied while a popup is open. Negative grows
    // upward from the saved bottom edge; zero grows downward. If neither side
    // has enough room, use the side with the larger available space and let the
    // host clamp only the unavoidable remainder.
    public static int PopupOffsetDelta(int oldHeight,int newHeight,bool wasResting,int topSpace,int bottomSpace){
        if(wasResting || newHeight<=oldHeight)return 0;
        int delta=newHeight-oldHeight;
        if(topSpace>=delta)return -delta;
        if(bottomSpace>=delta)return 0;
        return topSpace>=bottomSpace?-Math.Max(0,topSpace):0;
    }
    public static PopupViewportGeometry PopupViewport(int contentHeight,int requestedHeight,int topSpace,int bottomSpace){
        int extra=Math.Max(0,requestedHeight-contentHeight),top=Math.Max(0,topSpace),bottom=Math.Max(0,bottomSpace);
        if(extra==0)return new PopupViewportGeometry(0,0);
        if(top>=extra)return new PopupViewportGeometry(extra,0);
        if(bottom>=extra)return new PopupViewportGeometry(0,extra);
        int available=Math.Min(extra,top+bottom);
        // Share space across the edge the taskbar is nearest first, then use
        // the opposite edge. The web composer offsets by TopExtension, so its
        // screen rectangle remains fixed even when neither edge fits alone.
        int topUse=Math.Min(top,available);
        int bottomUse=Math.Min(bottom,available-topUse);
        if(topUse+bottomUse<available)topUse+=available-topUse-bottomUse;
        return new PopupViewportGeometry(topUse,bottomUse);
    }
    public static int LinkedHeight(int startWidth,int startHeight,int width,int verticalDelta=0,int available=MaximumHeight){
        return Height((int)Math.Round((double)startWidth*startHeight/Math.Max(1,width))+verticalDelta,available);
    }
    public static string ResizeEdge(string edge){switch(edge){case "n":case "s":case "e":case "w":case "ne":case "nw":case "se":case "sw":return edge;default:return "e";}}
    public static Rectangle ResizeBounds(Rectangle start,string edge,Point delta,Size available){
        edge=ResizeEdge(edge);bool west=edge.Contains("w"),north=edge.Contains("n"),horizontal=west||edge.Contains("e"),vertical=north||edge.Contains("s");
        int width=horizontal?Width(start.Width+(west?-delta.X:delta.X),available.Width):start.Width;
        int dy=vertical?(north?-delta.Y:delta.Y):0;
        int height=horizontal?LinkedHeight(start.Width,start.Height,width,dy,available.Height):Height(start.Height+dy,available.Height);
        return new Rectangle(west?start.Right-width:start.Left,north?start.Bottom-height:start.Top,width,height);
    }
}
}
