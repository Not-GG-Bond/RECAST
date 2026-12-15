using System;
using PSAICanvas;
class PropertiesReadPolicyTests {
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static void Main(){
        foreach(string field in new[]{"ComboBox","ComboBoxEx32","OWL.ControlBar","OWL.Palette","msctls_updown32","WindowsForms10.EDIT.app.0"}){
            var state=PhotoshopEditingState.Classify(true,true,field,true,false,false);
            Check(state==PropertiesInteraction.Editing && PropertiesReadPolicy.Defer(true,60000,state),field+" survives a pause without a visible caret");
        }
        Check(!PhotoshopEditingState.PanelClass("OWL.Document"),"Document surface is not a palette");
        Check(PropertiesReadPolicy.Defer(true,0),"Unknown/recent input never starts unsolicited PS read");
        Check(PropertiesReadPolicy.Defer(true,349),"Continuous input yields passive context reads");
        Check(!PropertiesReadPolicy.Defer(true,350),"Idle boundary permits bounded context discovery");
        Check(!PropertiesReadPolicy.Defer(true,uint.MaxValue),"Long idle remains eligible");
        Check(!PropertiesReadPolicy.Defer(false,0),"Explicit selection validation never uses idle deferral");
        Check(PropertiesReadPolicy.Defer(true,60000,PropertiesInteraction.Editing),"Slow native editing stays protected across long pauses");
        Check(PropertiesReadPolicy.Defer(true,60000,PropertiesInteraction.Unknown),"Unknown native editing state defers unsolicited COM");
        Check(!PropertiesReadPolicy.Defer(false,0,PropertiesInteraction.Editing),"Explicit target validation is not replaced by a stale cache");
        Check(!PropertiesReadPolicy.Defer(false,60000,PropertiesInteraction.Unknown),"Unknown passive state cannot suppress explicit target validation");
        Check(PhotoshopEditingState.ReleasedOptionsBar("PSViewC","OWL.ControlBar",2500),"a released PS options bar can resume returns after a quiet gap");
        Check(!PhotoshopEditingState.ReleasedOptionsBar("PSViewC","OWL.ControlBar",2499),"recent input in a custom control remains protected");
        Check(!PhotoshopEditingState.ReleasedOptionsBar("Edit","OWL.ControlBar",60000),"a numeric input never times out into an automatic return");
        Check(!PhotoshopEditingState.ReleasedOptionsBar("PSViewC","OWL.Palette",60000),"other panels do not qualify as a released options bar");
        Check(PhotoshopEditingState.Classify(true,true,"Edit",true,false,false)==PropertiesInteraction.Editing,"Selected numeric field remains editing while caret blink is off");
        Check(PhotoshopEditingState.Classify(true,true,"RICHEDIT50W",true,false,false)==PropertiesInteraction.Editing,"Rich text editing is protected");
        Check(PhotoshopEditingState.Classify(true,true,"PSViewC",true,true,false)==PropertiesInteraction.Editing,"Photoshop custom caret also counts as active editing");
        Check(PhotoshopEditingState.Classify(true,true,"PSViewC",true,false,true)==PropertiesInteraction.Editing,"Menu or held brush input yields unsolicited reads");
        Check(PhotoshopEditingState.Classify(true,true,"PSViewC",true,false,false)==PropertiesInteraction.Idle,"Canvas focus after edit permits refresh again");
        Check(PhotoshopEditingState.Classify(true,true,"",false,false,false)==PropertiesInteraction.Unknown,"Missing native focus is not assumed safe");
        Check(PhotoshopEditingState.Classify(false,true,"Edit",true,false,false)==PropertiesInteraction.Unknown,"Failed native state lookup never guesses idle");
        Check(PhotoshopEditingState.Classify(true,false,"Edit",true,true,false)==PropertiesInteraction.Idle,"Foreign application editor is not misclassified as Photoshop editing");
        Check(!PhotoshopEditingState.AllowsCrop(PropertiesInteraction.Editing,true),"Even a focused taskbar cannot override a held stroke or menu");
        Check(!PhotoshopEditingState.AllowsCrop(PropertiesInteraction.Unknown,false),"Unknown focus blocks confirmation");
        Check(PhotoshopEditingState.AllowsCrop(PropertiesInteraction.Unknown,true),"Embedded WebView can request its own crop");
        Check(PhotoshopEditingState.IndicatorFocus(PropertiesInteraction.Unknown,true)==PropertiesInteraction.Idle,"Own embedded prompt may refresh a missed selection");
        Check(PhotoshopEditingState.IndicatorFocus(PropertiesInteraction.Unknown,false)==PropertiesInteraction.Unknown,"Unrelated focus stays protected");
        Check(PhotoshopEditingState.IndicatorFocus(PropertiesInteraction.Editing,true)==PropertiesInteraction.Editing,"A held brush or active menu still blocks the indicator");
        Check(PropertiesReadPolicy.PassiveContext(false,false),"Cached legacy timer context is treated as passive");
        Check(PropertiesReadPolicy.PassiveContext(true,true),"Native timer remains passive");
        Check(!PropertiesReadPolicy.PassiveContext(true,false),"Explicit native selection still forces current target validation");
    }
}
