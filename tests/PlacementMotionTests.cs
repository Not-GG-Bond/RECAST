using System;
using PSAICanvas;
class PlacementMotionTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static void Main(){
        var motion=new PlacementMotion();
        uint previous=0, admitted=0, rawAdmitted=0;
        for(uint t=1000;t<=53000;t+=10){
            motion.Observe(t,true,previous);previous=t;
            if((t-1000)%PlacementPolicy.PollMilliseconds!=0)continue;
            if(PlacementPolicy.CanPlace(FillForeground.Photoshop,false,PlacementMotion.Elapsed(t,t)))rawAdmitted++;
            if(admitted==0 && PlacementPolicy.CanPlace(FillForeground.Photoshop,false,PlacementMotion.Elapsed(t,motion.LastAction(t,true))))admitted=t;
        }
        Check(rawAdmitted==0 && admitted>=1650 && admitted<=1850,"52s hover replay, old gate never opens, new gate at "+(admitted-1000)+"ms");
        Check(motion.LastAction(53000,false)==53000,"a different app keeps its strict input clock");
        Check(PlacementPolicy.CrossCanvas(2500,motion.LastAction(53000,true)==1000,true,false),"PS cross-canvas can finish while pointer travels");
        Check(!PlacementPolicy.CrossCanvas(2499,true,true,false),"cross-canvas still needs a longer gap");
        motion.Observe(53010,false,53000);
        motion.Observe(56000,true,53010);
        Check(!PlacementPolicy.CanPlace(FillForeground.Photoshop,true,2990),"a held stroke remains blocked even with hover events");
        motion.Observe(56010,false,56000);motion.Observe(56650,true,56010);
        Check(!PlacementPolicy.CanPlace(FillForeground.Photoshop,false,56650-motion.LastAction(56650,true)),"release restarts the drawing gap");
        motion.Observe(56660,true,56650);
        Check(PlacementPolicy.CanPlace(FillForeground.Photoshop,false,56660-motion.LastAction(56660,true)),"after 650ms drawing gap hovering no longer postpones placement");
        motion.Observe(56670,false,56660);motion.Observe(56700,true,56670);
        Check(motion.LastAction(56700,true)==56670,"wheel and button actions interrupt a hover chain");
        Check(motion.LastAction(56705,true)==56705,"other input without a matching mouse sample uses raw time");
        motion.Observe(56710,true,56705);
        Check(motion.LastAction(56710,true)==56710,"typing between moves interrupts a hover chain");
        Check(PhotoshopEditingState.Classify(true,true,"Edit",true,false,false)==PropertiesInteraction.Editing && PhotoshopEditingState.Classify(true,true,"PSViewC",true,true,false)==PropertiesInteraction.Editing,"numeric field and text caret stay protected");
        Check(PhotoshopEditingState.Classify(true,true,"PSViewC",true,false,true)==PropertiesInteraction.Editing,"drag and capture stay protected");
        Check(!PlacementPolicy.CanPlace(FillForeground.Dialog,false,99999),"dialog remains blocked");
        motion.Reset();Check(motion.LastAction(56710,true)==56710,"new queue discards old movement history");
        Check(PlacementMotion.Elapsed(400,UInt32.MaxValue-249)==650 && PlacementMotion.Elapsed(100,101)==0,"uptime wraps safely and future input fails closed");
    }
}
