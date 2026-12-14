using System;
using System.Collections.Generic;
using System.IO;
using PSAICanvas;
class ColorMatchIntentTests {
    static int passed;
    static void Check(bool value,string message){if(!value)throw new Exception(message);passed++;Console.WriteLine("PASS: "+message);}
    static void Main(){
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        foreach(string prompt in new[]{"", "食材换成番茄", "将锅改成珊瑚红", "不要变暖，保持颜色，去偏红", "保持原图白平衡与曝光", "不要重新调色，不加暖色或红色滤镜", "暖金材质，不改变背景", "Do not add warm lighting; preserve original white balance", "keep original lighting unchanged", "保持当前暖光，只增加一个鸡蛋", "画面不要偏红，保持白平衡", "不改变原图曝光"}){
            var plan=new GenerationPlan();plan.ConfigureColorIntent(prompt);Check(plan.colorMatchIntent=="preserve-original","original-intent policy: "+prompt);
        }
        foreach(string prompt in new[]{"暖光", "全图调色", "重新打光", "加入冷色调", "改成夕阳下的画面", "change white balance", "warm lighting", "不要变暗，但要暖光", "preserve shape but change lighting", "Change the scene to golden hour", "把整张图转为黑白照片", "保持形状并改为黑白", "改成暖光厨房并保持产品位置", "Change the lighting to warm and keep the product position"}){
            var plan=new GenerationPlan();plan.ConfigureColorIntent(prompt);Check(plan.colorMatchIntent=="creative-lighting","creative-intent policy: "+prompt);
        }
        string[,] histories={
            {"preserve-original","改成暖光厨房\n不要暖光了，恢复原图色彩，只增加一个鸡蛋\n生成"},
            {"preserve-original","把整张图转为黑白照片\n取消黑白，保持当前原图颜色，只换食材\n生成"},
            {"creative-lighting","保持原图色彩\n改为暖光厨房\n生成"},
            {"creative-lighting","改成暖光厨房\n保持产品位置，只增加一个鸡蛋\n生成"},
            {"preserve-original","暖光\n不要暖光了\n生成"},
            {"preserve-original","Change the scene to golden hour\nCancel golden hour; restore the original color\nGenerate"},
            {"creative-lighting","暖光\n黑白\n取消黑白\n生成"},
            {"creative-lighting","暖光\n取消暖光改成冷光\n生成"},
            {"preserve-original","黑白\n恢复原图色彩\n生成"},
            {"creative-lighting","暖光\n取消暖光\n改成黑白\n生成"}
        };
        for(int i=0;i<histories.GetLength(0);i++){
            var plan=new GenerationPlan();plan.ConfigureColorIntent(histories[i,1]);Check(plan.colorMatchIntent==histories[i,0],"effective chronological intent: "+histories[i,1].Replace("\n"," | "));
        }
        var frozen=new GenerationPlan();frozen.ConfigureColorIntent("保持原图颜色");var saved=Json.Encode(frozen);frozen.ConfigureColorIntent("暖光");
        Check(Json.Str(Json.Object(saved),"colorMatchIntent")=="preserve-original","serialized request intent is independent of later input edits");
        Check(new GenerationPlan().colorMatchIntent==null,"old journals have no new global-correction authorization");
        string generation=File.ReadAllText("host/CreationGeneration.cs");
        Check(generation.Contains("plan.ConfigureRequestColorIntent(data,instruction,creationId.Length>0,moveRepair)"),"real generation plan routes frozen user intent before API prompt wrapping");
        string creation=File.ReadAllText("host/CreationWindow.cs");
        Check(creation.Contains("project.ColorIntentUserRequest(instruction)"),"real creation entry carries structured user requests from the selected branch");
        var legacy=new GenerationPlan();legacy.ConfigureRequestColorIntent(new Dictionary<string,object>(),"暖光",true,false);
        Check(legacy.colorMatchIntent=="unverified-intent","legacy creation without intent proof cannot opt into a global correction");
        Branches();
        Console.WriteLine("TOTAL "+passed);
    }
    static void Branches(){
        var p=new CreationProject();var s=p.Scene;
        p.rules="保持原图颜色";p.Remember("你","产品位置不变");
        s.versions.Add(new CreationVersion{id="a"});p.SelectVersion("a");p.Remember("你","保持原图色彩");
        s.versions.Add(new CreationVersion{id="b",parentVersion="a"});p.SelectVersion("b");p.Remember("你","改成暖光厨房");
        p.Remember("AI","把整张图转为黑白照片");p.RememberStage("全图改为黑白");
        s.versions.Add(new CreationVersion{id="c",parentVersion="a"});p.SelectVersion("c");p.Remember("你","只增加一个鸡蛋");
        var text=p.ColorIntentUserRequest("生成");var plan=new GenerationPlan();plan.ConfigureColorIntent(text);
        Check(plan.colorMatchIntent=="preserve-original","warm sibling cannot disable correction on an original-color branch");
        Check(text.Contains("产品位置不变") && text.Contains("保持原图色彩") && text.Contains("只增加一个鸡蛋"),"initial, ancestor and selected-version requests remain in the snapshot");
        Check(!text.Contains("暖光") && !text.Contains("黑白"),"sibling users, assistants and summaries do not enter color-intent text");
        p.SelectVersion("b");plan.ConfigureColorIntent(p.ColorIntentUserRequest("生成"));
        Check(plan.colorMatchIntent=="creative-lighting","selecting the warm branch restores its own requested lighting");
        p.SelectVersion("c");p.Remember("你","改成暖光厨房");plan.ConfigureColorIntent(p.ColorIntentUserRequest("生成"));
        Check(plan.colorMatchIntent=="creative-lighting","new explicit lighting on the current branch is preserved");
        p.Remember("你","不要暖光了，恢复原图色彩");plan.ConfigureColorIntent(p.ColorIntentUserRequest("生成"));
        Check(plan.colorMatchIntent=="preserve-original","current-branch withdrawal overrides its earlier lighting in order");
        var q=new CreationProject();q.Scene.versions.Add(new CreationVersion{id="a"});q.SelectVersion("a");q.Remember("你","改成暖光厨房");
        q.Scene.versions.Add(new CreationVersion{id="b",parentVersion="a"});q.SelectVersion("b");q.Remember("你","取消暖光，恢复原图色彩");
        q.Scene.versions.Add(new CreationVersion{id="c",parentVersion="a"});q.SelectVersion("c");q.Remember("你","只换食材");
        plan.ConfigureColorIntent(q.ColorIntentUserRequest("生成"));
        Check(plan.colorMatchIntent=="creative-lighting","sibling withdrawal cannot cancel inherited warm lighting");
        Check(q.ColorIntentUserRequest("生成").IndexOf("取消暖光",StringComparison.Ordinal)<0,"sibling cancellation is absent from the actual color snapshot");
        Check(!q.Context().Contains("取消暖光") && q.Context().Contains("改成暖光厨房"),"planning and color evidence share the same ancestry filter");
        string frozen=p.ColorIntentUserRequest("生成");p.Remember("你","改为黑白照片");
        Check(!frozen.Contains("黑白") && p.ColorIntentUserRequest("生成").Contains("黑白"),"captured color-intent string does not change with later discussion");
        var legacy=new CreationProject();legacy.Scene.context.Add("你：保持原图颜色");legacy.Scene.context.Add("AI：改成暖光厨房");
        plan.ConfigureColorIntent(legacy.ColorIntentUserRequest("生成"));
        Check(plan.colorMatchIntent=="preserve-original","legacy root history still imports user text without assistant instructions");
        var restored=Json.Serializer().Deserialize<CreationProject>(Json.Encode(q));plan.ConfigureColorIntent(restored.ColorIntentUserRequest("生成"));
        Check(plan.colorMatchIntent=="creative-lighting","saved structured ancestry remains authoritative after reopening");
        q.Next();plan.ConfigureColorIntent(q.ColorIntentUserRequest("生成"));
        Check(plan.colorMatchIntent=="preserve-original","next scene does not inherit the previous scene's local lighting request");
    }
}
