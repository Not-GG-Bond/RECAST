using System;
using PSAICanvas;
class PlacementPolicyTests {
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void Main(){
        Check(PlacementPolicy.CanPlace(FillForeground.Taskbar,false,30000),"generation can auto-load while the taskbar still has focus; no Photoshop click required");
        Check(PlacementPolicy.CanPlace(FillForeground.Photoshop,false,2200),"idle Photoshop accepts automatic layer return");
        Check(PlacementPolicy.CanPlace(FillForeground.Other,false,500),"background Photoshop can receive results while another app is foreground");
        Check(PlacementPolicy.CanPlace(FillForeground.Other,false,0) && !PlacementPolicy.CanPlace(FillForeground.Other,true,30000),"other-app activity does not starve background return; a held pointer defers it");
        Check(!PlacementPolicy.CanPlace(FillForeground.Dialog,false,30000),"Photoshop dialogs defer automatic layer return");
        Check(!PlacementPolicy.CanPlace(FillForeground.Photoshop,true,30000),"held drawing or navigation keys defer placement");
        Check(PlacementPolicy.CanPlace(FillForeground.Taskbar,false,0) && !PlacementPolicy.CanPlace(FillForeground.Photoshop,false,649) && PlacementPolicy.CanPlace(FillForeground.Photoshop,false,650),"wait for a quiet gap between strokes");
    }
}
