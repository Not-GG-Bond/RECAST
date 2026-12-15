using System;
using PSAICanvas;
class CanvasIndicatorVisitTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static void Main(){
        var state=new CanvasIndicatorVisit();int reads=0;
        for(int i=0;i<36000;i++){if(state.Observe(false)){state.Consume();reads++;}}
        Check(reads==0,"Canvas and other windows never trigger a query, even at rest");
        Check(state.Observe(true) && state.Observe(true),"Guarded input does not spend a visit");
        for(int i=0;i<600;i++){if(state.Observe(true)){state.Consume();reads++;}}
        Check(reads==1,"A sustained hover, failure or typing pause cannot form a retry loop");
        Check(!state.Observe(false) && state.Observe(true),"New visit can refresh selection");
        state.Consume();state.Reset();Check(state.Observe(true),"A changed document can refresh");
        Check(!CanvasIndicatorVisit.PointerOver(IntPtr.Zero),"Missing handles never allow a script");
    }
}
