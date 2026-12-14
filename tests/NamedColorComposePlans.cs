using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using PSAICanvas;
class NamedColorComposePlans {
    static void Main(string[] args){
        // The baseline is the frozen, shipped 177 EXE. The fixed plans come
        // from the same complete host compilation as the intent assertions.
        var old=Assembly.LoadFile(Path.GetFullPath(args[0])).GetType("PSAICanvas.GenerationPlan",true);
        var rows=new List<object>();
        string[] texts={"把整张画面改成蓝色调，保持产品位置不变","整体改成青橙色调，保持构图不变"};
        int[][] shifts={new[]{0,0,6},new[]{5,-3,-5}};
        for(int i=0;i<texts.Length;i++){
            object baseline=Activator.CreateInstance(old);old.GetMethod("ConfigureColorIntent").Invoke(baseline,new object[]{texts[i]});
            var fixedPlan=new GenerationPlan {width=160,height=120,paddedWidth=160,paddedHeight=120,sourceSize=true};fixedPlan.ConfigureColorIntent(texts[i]);
            var previous=Json.Object(Json.Encode(fixedPlan));previous["colorMatchIntent"]=old.GetField("colorMatchIntent").GetValue(baseline);
            rows.Add(new{prompt=texts[i],shift=shifts[i],baseline=previous,fixedPlan=fixedPlan});
        }
        File.WriteAllText(args[1],Json.Encode(new{rows=rows}));
    }
}
