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
        target["active"]=true;Check(PendingPlacement.ActiveTarget(r,target),"return to original");
        target["docName"]="renamed.psd";Check(!PendingPlacement.ActiveTarget(r,target),"unreconciled name change blocked");
        PendingPlacement.Reconcile(new[]{r},new[]{target},"session");
        Check(r.Pending && PendingPlacement.ActiveTarget(r,target),"same session Save As follows new title");
        PendingPlacement.Reconcile(new[]{r},new[]{target},"other-session");
        Check(!r.Pending&&PendingPlacement.Detached(r),"foreign session detached");
    }
}
