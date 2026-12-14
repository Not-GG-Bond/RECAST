using System;
using System.Drawing;
using PSAICanvas;
class TaskbarSizingTests {
    static int passed;
    static void Check(bool value,string text){if(!value)throw new Exception(text);passed++;Console.WriteLine("PASS: "+text);}
    static Rectangle ComposerBounds(int hostTop,int hostHeight,int contentHeight,int contentTop){
        return new Rectangle(413,hostTop+contentTop,1269,contentHeight);
    }
    static void Main(){try{
        Check(TaskbarSizing.MinimumWidth==460 && TaskbarSizing.MinimumHeight==170,"compact minimum is 460 by 170");
        Check(TaskbarSizing.RestingSize(96)==new Size(500,40) && TaskbarSizing.RestingSize(120)==new Size(625,50) && TaskbarSizing.RestingSize(144)==new Size(750,60),"resting strip retains 500 by 40 logical pixels across desktop scaling");
        Check(TaskbarSizing.RestingShift(new Size(1320,420),new Size(500,40))==new Point(410,380),"resting geometry preserves the bottom center of the editing taskbar");
        Check(TaskbarSizing.Width(300)==460 && TaskbarSizing.Height(100)==170,"both resize axes can reach the compact minimum");
        Check(TaskbarSizing.Width(1472)==1472 && TaskbarSizing.Height(170)==170,"existing wide taskbar can retain its width while becoming thinner");
        Check(TaskbarSizing.LinkedHeight(1472,200,1472,-30)==170,"corner resize lowers the current 200-pixel height to 170 without changing width");
        Check(TaskbarSizing.LinkedHeight(1472,170,1100)==227 && TaskbarSizing.LinkedHeight(1472,170,460)==544,"narrowing retains inverse width-to-height linkage above the new floor");
        Check(TaskbarSizing.LinkedHeight(900,264,1200)==198 && TaskbarSizing.LinkedHeight(900,264,1600)==170,"widening can lower height below the previous 200-pixel floor");
        Check(TaskbarSizing.LinkedHeight(900,264,600)==396 && TaskbarSizing.LinkedHeight(900,264,900)==264,"existing narrower and default geometry remain consistent");
        Check(TaskbarSizing.LinkedHeight(1472,170,460,0,400)==400,"linked height still respects available Photoshop space");
        Check(TaskbarSizing.Width(99999)==2560 && TaskbarSizing.Height(99999)==900,"maximum resize limits remain bounded");
        Check(TaskbarSizing.Width(1800,1200)==1200 && TaskbarSizing.Height(800,600)==600,"available width and height continue to constrain resizing");
        Check(TaskbarSizing.PopupViewportHeight(170,1200)==530 && TaskbarSizing.PopupViewportHeight(264,1200)==624,"temporary popup viewport adds room without changing the saved composer height");
        Check(TaskbarSizing.PopupViewportHeight(170,420)==420 && TaskbarSizing.PopupViewportHeight(170,90)==170,"temporary popup viewport respects host bounds and never shrinks the taskbar");
        int panelY=1222,expandedY=TaskbarSizing.PopupOffset(panelY,170,530,false);
        Check(expandedY==862 && TaskbarSizing.PopupOffset(expandedY,530,170,false)==panelY,"temporary viewport grows upward and closing restores the exact saved position");
        Check(TaskbarSizing.PopupOffsetDelta(170,530,false,500,20)==-360,"popup grows upward when there is room above");
        Check(TaskbarSizing.PopupOffsetDelta(170,530,false,20,500)==0,"popup grows downward when the taskbar is near the top edge");
        Check(TaskbarSizing.PopupOffsetDelta(170,530,false,100,80)==-100,"popup uses the larger available side when neither side fits fully");
        Check(TaskbarSizing.PopupOffsetDelta(40,530,true,0,900)==0,"resting strip keeps its saved anchor while expanding");
        Check(TaskbarSizing.PopupOffsetDelta(170,530,false,20,500)==0,"downward popup keeps the top anchor for the web composer");
        Check(TaskbarSizing.PopupOffset(200,40,530,true)==200,"opening a popup from the resting strip does not corrupt its normal anchor");
        var splitPopup=TaskbarSizing.PopupViewport(170,530,100,300);
        int originalComposerTop=1000,expandedWindowTop=originalComposerTop-splitPopup.TopExtension;
        Check(splitPopup.TopExtension==100 && splitPopup.BottomExtension==260 && splitPopup.Height==360,"popup expansion shares 360 pixels across 100px top and 300px bottom space");
        var originalComposer=ComposerBounds(originalComposerTop,170,170,0);
        var expandedComposer=ComposerBounds(expandedWindowTop,530,170,splitPopup.TopExtension);
        Check(expandedComposer==originalComposer,"split expansion preserves the composed taskbar screen rectangle exactly");
        Check(TaskbarSizing.PopupViewport(170,530,500,20).TopExtension==360 && TaskbarSizing.PopupViewport(170,530,20,500).BottomExtension==360,"popup expansion uses the side with enough space near either screen edge");
        var constrainedPopup=TaskbarSizing.PopupViewport(170,530,100,80);
        Check(constrainedPopup.Height==180 && constrainedPopup.TopExtension==100 && constrainedPopup.BottomExtension==80,"when the whole requested extension cannot fit, the host viewport shrinks to the safe available area");
        int restoredWindowTop=expandedWindowTop+splitPopup.TopExtension;
        var closedComposer=ComposerBounds(restoredWindowTop,170,170,0);
        Check(closedComposer==originalComposer && restoredWindowTop==originalComposerTop,"closing a split popup restores the original composer rectangle and saved window anchor");
        var topPopup=TaskbarSizing.PopupViewport(170,530,20,500);
        var topComposer=ComposerBounds(1000,530,170,topPopup.TopExtension);
        Check(topComposer==ComposerBounds(1000,170,170,0),"popup near the Photoshop top keeps the composer fixed while expanding below");
        var bottomPopup=TaskbarSizing.PopupViewport(170,530,500,20);
        var bottomComposer=ComposerBounds(1000-bottomPopup.TopExtension,530,170,bottomPopup.TopExtension);
        Check(bottomComposer==ComposerBounds(1000,170,170,0),"popup near the Photoshop bottom keeps the composer fixed while expanding above");
        var expanded=TaskbarSizing.Expanded(460,170,1280,800);Check(expanded.Width==820 && expanded.Height==620,"expanding a compact editor provides a useful reading area");
        expanded=TaskbarSizing.Expanded(1472,170,1280,500);Check(expanded.Width==1280 && expanded.Height==500,"expanded editor stays inside the available Photoshop workspace");
        var start=new Rectangle(300,200,900,264);var available=new Size(1600,900);
        var next=TaskbarSizing.ResizeBounds(start,"s",new Point(100,80),available);Check(next==new Rectangle(300,200,900,344),"bottom edge changes only height even when pointer drifts sideways");
        next=TaskbarSizing.ResizeBounds(start,"n",new Point(100,70),available);Check(next==new Rectangle(300,270,900,194) && next.Bottom==start.Bottom,"top edge changes only height and keeps the bottom edge fixed");
        next=TaskbarSizing.ResizeBounds(start,"w",new Point(150,30),available);Check(next.Width==750 && next.Height==317 && next.Right==start.Right && next.Top==start.Top,"left edge retains width-height linkage and keeps the opposite side fixed");
        next=TaskbarSizing.ResizeBounds(start,"e",new Point(300,80),available);Check(next==new Rectangle(300,200,1200,198),"right edge retains inverse width-height linkage without vertical pointer drift");
        next=TaskbarSizing.ResizeBounds(start,"nw",new Point(300,100),available);Check(next.Width==600 && next.Height==296 && next.Right==start.Right && next.Bottom==start.Bottom,"northwest corner keeps both opposite edges fixed");
        foreach(string edge in new[]{"ne","nw","se","sw"}){next=TaskbarSizing.ResizeBounds(start,edge,new Point(140,25),available);Check((edge.Contains("w")?next.Right==start.Right:next.Left==start.Left) && (edge.Contains("n")?next.Bottom==start.Bottom:next.Top==start.Top),edge+" corner preserves its opposite anchor");}
        next=TaskbarSizing.ResizeBounds(start,"n",new Point(0,10000),available);Check(next.Height==170 && next.Width==900 && next.Bottom==start.Bottom,"independent height resizing stops at the compact floor without moving the anchor");
        next=TaskbarSizing.ResizeBounds(start,"sw",new Point(-10000,10000),new Size(1280,600));Check(next.Width==1280 && next.Height==600,"corner resizing respects both workspace limits");
        Check(TaskbarSizing.ResizeEdge(null)=="e" && TaskbarSizing.ResizeEdge("invalid")=="e","older resize commands and invalid directions safely fall back to the right edge");
        Console.WriteLine(passed+" PASS, 0 FAIL");
    }catch(Exception error){Console.WriteLine("FAIL: "+error.Message);Environment.ExitCode=1;}}
}
