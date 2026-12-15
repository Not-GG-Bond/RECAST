using System;
using System.Collections.Generic;
using System.IO;
using PSAICanvas;
class ReferenceInputTests {
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static Dictionary<string,object> Ref(string image,string role="identity",string note=""){return new Dictionary<string,object>{{"name","reference.png"},{"dataUrl",image},{"role",role},{"note",note}};}
    static void Reject(Action action,string label){bool rejected=false;try{action();}catch{rejected=true;}Check(rejected,label);}
    static void Main(string[] args){
        string image=File.ReadAllText(args[0]);
        Check(ReferenceInput.Read(new Dictionary<string,object>()).Length==0,"old requests work without references");
        var input=new Dictionary<string,object>{{"references",new[]{Ref(image),Ref(image,"style","cool metal"),Ref(image,"composition")}}};
        var references=ReferenceInput.Read(Json.Object(Json.Encode(input)));
        string guide=ReferenceInput.Guide("replace only here",references);
        Check(references.Length==3 && references[0].DataUrl==image && references[1].Role=="style","reference bytes, roles and input order preserved");
        Check(guide.Contains("图片1是 Photoshop") && guide.Contains("图片2（参考图1）") && guide.Contains("图片3（参考图2）") && guide.Contains("风格／材质") && guide.Contains("构图／姿态") && guide.Contains("cool metal") && guide.EndsWith("replace only here"),"explicit base-image mapping and reference role guide");
        Check(ReferenceInput.Guide("plain",new ReferenceInput[0])=="plain","no-reference instruction unchanged");
        string global=ReferenceInput.Guide("整体调整光照",references,true);
        Check(global.Contains("用户要求的整张画面内容") && global.Contains("应用到用户指定的整张画面") && !global.Contains("用户指定的选区") && global.EndsWith("整体调整光照"),"global edit reference guidance uses the entire image without forcing a local selection");
        var baseOnly=ReferenceInput.Read(new Dictionary<string,object>{{"prompt","只调整 @当前画面 的高光"}});
        string baseGuide=ReferenceInput.Guide("只调整 @当前画面 的高光",baseOnly);
        Check(baseOnly.Length==0 && baseGuide.Contains("图片1是 Photoshop 待编辑底图，对应提示词中的 @当前画面") && baseGuide.Contains("本次生成时从 PS 读取的画面／选区上下文") && !baseGuide.Contains("图片2（参考图") && baseGuide.EndsWith("只调整 @当前画面 的高光"),"current canvas mention maps to the actual base without creating an uploaded reference");
        Check(ReferenceInput.Guide("保留 ＠当前画面",new ReferenceInput[0]).Contains("对应提示词中的 @当前画面"),"full-width current canvas mention receives the same mapping");
        Check(guide.Contains("“当前画面”“当前 PS 画面”“底图”或“原图”均指图片1") && guide.Contains("与本次请求的图片顺序编号不同"),"current canvas aliases are distinct from uploaded reference labels");
        var automatic=ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{Ref(image,"auto")}}});
        string automaticGuide=ReferenceInput.Guide("只参考光影 @参考图1",automatic);
        Check(automatic[0].Role=="auto" && automaticGuide.Contains("按用户提示词确定") && automaticGuide.Contains("未明确要求替换主体时保持底图主体身份和结构") && automaticGuide.EndsWith("只参考光影 @参考图1"),"automatic references follow prompt purpose instead of forcing product replacement");
        var a=Ref(image);var b=Ref(image,"style");a["mentionId"]=7;b["mentionId"]=12;
        var mentioned=ReferenceInput.Read(new Dictionary<string,object>{{"prompt","use @参考图12 with @参考图7"},{"references",new[]{a,b}}});
        string mapped=ReferenceInput.Guide("use @参考图12 with @参考图7",mentioned);
        Check(mapped.Contains("图片2（参考图7）对应提示词中的 @参考图7") && mapped.Contains("图片3（参考图12）对应提示词中的 @参考图12") && mentioned[0].DataUrl==image,"stable mention labels map to the actual ordered API images");
        string combined=ReferenceInput.Guide("在 @当前画面 中使用 @参考图12 的材质，保留 @参考图7 的外形",mentioned);
        Check(combined.Contains("图片1是 Photoshop 待编辑底图，对应提示词中的 @当前画面") && combined.Contains("图片2（参考图7）对应提示词中的 @参考图7") && combined.Contains("图片3（参考图12）对应提示词中的 @参考图12") && combined.EndsWith("在 @当前画面 中使用 @参考图12 的材质，保留 @参考图7 的外形"),"current canvas and nonconsecutive uploaded labels remain separate in one prompt");
        Reject(()=>ReferenceInput.Guide("@当前画面 中放入 @参考图1",new ReferenceInput[0]),"current canvas mention never validates a missing uploaded reference");
        ReferenceInput.ValidateMentions("use ＠参考图12",mentioned);
        Reject(()=>ReferenceInput.Read(new Dictionary<string,object>{{"prompt","@参考图1"},{"references",new[]{a,b}}}),"removed reference mention rejected before capture or API request");
        Reject(()=>ReferenceInput.Guide("@参考图1",new ReferenceInput[0]),"stale mentions rejected even without attachments");
        b["mentionId"]=7;Reject(()=>ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{a,b}}}),"duplicate mention labels rejected");
        a["mentionId"]=-1;Reject(()=>ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{a}}}),"invalid mention labels rejected");
        Check(ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{Ref(image),Ref(image),Ref(image),Ref(image),Ref(image),Ref(image),Ref(image),Ref(image)}}}).Length==8,"eight chat references pass without an arbitrary four-image truncation");
        var snapshot=Ref(image,"auto");snapshot["source"]="canvas";snapshot["mentionId"]=1;
        var withCanvas=ReferenceInput.Read(new Dictionary<string,object>{{"prompt","@参考图1 @参考图5"},{"references",new[]{snapshot,Ref(image),Ref(image),Ref(image),Ref(image)}}});
        Check(withCanvas.Length==5 && withCanvas[0].Source=="canvas" && withCanvas[0].MentionId==1 && withCanvas[4].MentionId==5,"current canvas keeps all four external references and ordered image numbers");
        string snapshotGuide=ReferenceInput.Guide("保留 @参考图1 的构图",withCanvas);
        Check(snapshotGuide.Contains("图片2（参考图1）对应提示词中的 @参考图1") && snapshotGuide.Contains("当前画面完整合成快照") && snapshotGuide.Contains("最终编辑位置与尺寸仍以图片1"),"current canvas snapshot maps to actual extra API image without replacing editing base");
        Check(snapshotGuide.Contains("“图1”“参考图1”或“@图1”") && snapshotGuide.Contains("“图N”“参考图N”“@图N”或“@参考图N”") && !snapshotGuide.Contains("“当前画面”“当前 PS 画面”“底图”或“原图”均指图片1"),"natural image labels map to UI references without contradicting the captured whole-canvas snapshot");
        snapshot["mentionId"]=2;var reorderedCanvas=ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{Ref(image),snapshot}}});
        Check(reorderedCanvas[1].Source=="canvas" && reorderedCanvas[1].MentionId==2 && ReferenceInput.Guide("使用图2的构图",reorderedCanvas).Contains("图片3（参考图2）"),"dragged canvas snapshot uses its displayed ordinal and actual API image position");
        var duplicateCanvas=new Dictionary<string,object>(snapshot);duplicateCanvas["mentionId"]=3;
        Reject(()=>ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{snapshot,duplicateCanvas}}}),"duplicate current canvas snapshots are rejected");snapshot["mentionId"]=1;
        var invalidSource=Ref(image);invalidSource["source"]="current";Reject(()=>ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{invalidSource}}}),"uncaptured current-image token cannot pretend to be a canvas snapshot");
        Reject(()=>ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{Ref(image,"invalid")}}}),"invalid roles rejected");
        Reject(()=>ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{Ref(image,"style",new string('x',501))}}}),"overlong notes rejected");
        Reject(()=>ApiClient.ValidateReferenceImage(image.Replace("image/png","image/jpeg")),"MIME must match actual bytes");
        Reject(()=>ApiClient.ValidateReferenceImage("data:image/png;base64,aW52YWxpZA=="),"invalid image signature rejected");
        byte[] large=new byte[12*1024*1024+1],original=Convert.FromBase64String(image.Substring(image.IndexOf(',')+1));Array.Copy(original,large,Math.Min(1024,original.Length));
        string big=ApiClient.DataUrl(large);
        var batch=ReferenceInput.Read(new Dictionary<string,object>{{"references",new[]{Ref(big),Ref(big),Ref(big)}}});
        Check(batch.Length==3 && batch[2].DataUrl==big,"references above 12 MiB each and 32 MiB together remain intact");
    }
}
