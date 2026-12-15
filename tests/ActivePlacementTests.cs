using System;
using System.Collections.Generic;
using PSAICanvas;
using Map=System.Collections.Generic.Dictionary<string,object>;
class ActivePlacementTests {
    static void Check(bool pass,string label){if(!pass)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static void Main(){
        var r=new FillResult{Pending=true,Meta=new Map{{"docId",7},{"docName","original.psd"},{"photoshopSession","session"}}};
        var target=new Map{{"docId",7},{"docName","original.psd"},{"active",false}};
        var other=new Map{{"docId",8},{"docName","original.psd"},{"active",true}};
        Check(!PendingPlacement.ActiveTarget(r,target),"inactive original waits");
        Check(!PendingPlacement.ActiveTarget(r,other),"same name in another document blocked");
        r.Meta["docWidth"]=r.Meta["docHeight"]=64;
        var docs=new[]{other,target};var queue=new[]{r};
        Check(PendingPlacement.Eligible(queue,docs,"session",false).Length==0,"defer while painting");
        Check(PendingPlacement.Eligible(queue,docs,"session",true).Length==1,"idle returns pending without a preview slot");
        Check(PendingPlacement.Eligible(queue,docs,"different",true).Length==0,"reject different process");
        Check(PendingPlacement.Eligible(queue,new[]{other},"session",true).Length==0,"reject wrong ID same name");
        Check(PendingPlacement.Eligible(queue,new[]{target},"session",true).Length==0,"missing active document blocks write");
        Check(!PlacementPolicy.CrossCanvas(2499,true,true,false) && PlacementPolicy.CrossCanvas(2500,true,true,false),"continuous quiet threshold");
        Check(!PlacementPolicy.CrossCanvas(9000,false,true,false) && !PlacementPolicy.CrossCanvas(9000,true,false,false) && !PlacementPolicy.CrossCanvas(9000,true,true,true),"input, focus or held key interrupt commit");
        target["active"]=true;Check(PendingPlacement.ActiveTarget(r,target),"return to original");
        target["docName"]="renamed.psd";Check(!PendingPlacement.ActiveTarget(r,target),"unreconciled name change blocked");
        PendingPlacement.Reconcile(new[]{r},new[]{target},"session");
        Check(r.Pending && PendingPlacement.ActiveTarget(r,target),"same session Save As follows new title");
        PendingPlacement.Reconcile(new[]{r},new[]{target},"other-session");
        Check(!r.Pending&&PendingPlacement.Detached(r),"foreign session detached");
    }
}
