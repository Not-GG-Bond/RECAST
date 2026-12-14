using System;
using System.Reflection;
using PSAICanvas;
using Map=System.Collections.Generic.Dictionary<string,object>;
class ProviderDirectoryTests {
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void Main(){
        var item=new Map{{"provider","dreamina"},{"authenticated",false},{"remainingCredits",0},{"token","private"}};
        foreach(var source in new object[]{new object[]{item},new Map{{"dreamina",item}}}){
            var state=(Map)DesignFlow.ProviderStates(new Map{{"providers",source}})["dreamina"];
            Check(state.Count==2&&!(bool)state["authenticated"]&&(decimal)state["remainingCredits"]==0,"Whitelist, offline, zero balance");
        }
        var price=new Map{{"creditsPerImage",12},{"secret","private"}};
        var tiers=new Map{{"4K",price}};
        var model=new Map{{"channel","dreamina"},{"id","test"},{"pricing",new Map{{"byResolution",tiers}}}};
        var dir=new Map{{"apiModels",new object[]{model}}};
        var method=typeof(DesignFlow).GetMethod("NormalizeModels",BindingFlags.NonPublic|BindingFlags.Static);
        var result=(DesignFlowModel[])method.Invoke(null,new object[]{dir,""});
        var tier=(Map)((Map)result[0].pricing["byResolution"])["4K"];
        Check(tier.Count==1&&(decimal)tier["creditsPerImage"]==12,"4K price without private data");
    }
}
