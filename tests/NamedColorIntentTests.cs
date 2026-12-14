using System;
using System.Reflection;
using PSAICanvas;
class NamedColorIntentTests {
    static int passed,failed;
    static void Case(string expected,string text){
        var plan=new GenerationPlan();plan.ConfigureColorIntent(text);
        bool ok=plan.colorMatchIntent==expected;
        Console.WriteLine((ok?"PASS: ":"FAIL: ")+expected+" | "+text.Replace("\n"," / ")+" | actual="+plan.colorMatchIntent);
        if(ok)passed++;else failed++;
    }
    static void Main(string[] args){
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        foreach(string text in new[]{
            "把整张画面改成蓝色调，保持产品位置不变",
            "整体改成青橙色调，保持构图不变",
            "将整幅图片调成紫色调", "全图采用绿色系", "场景调为蓝色的色彩风格",
            "将画面的色调调成蓝色",
            "调成蓝色调", "青橙色调",
            "Change the whole image to a blue tone and keep the product position",
            "Make the scene teal and orange color palette", "Use a blue color palette",
            "保持产品形状并将画面调成蓝色调",
            "整体改为蓝色调\n生成", "整体改为蓝色调\n只增加一个鸡蛋\n生成"
        })Case("creative-lighting",text);
        foreach(string text in new[]{
            "把锅改成蓝色，保持画面其他颜色不变", "把品牌标志改成蓝色", "把锅改成蓝色调", "将品牌配色改成蓝色调",
            "把产品整体改成蓝色调", "把锅整体改成蓝色调", "把品牌整体改成蓝色调",
            "把画面里的锅改成蓝色调", "给画面增加蓝色调味罐", "画面中蓝色调味罐的位置不变",
            "不要把整张画面改成蓝色调", "不要蓝色调，保持原图颜色", "保持当前蓝色调，只增加鸡蛋",
            "Change the pan to blue", "Make the logo a blue tone", "Do not change the whole image to a blue tone"
        })Case("preserve-original",text);
        Case("preserve-original","整体改成蓝色调\n取消蓝色调\n生成");
        Case("preserve-original","整体改成蓝色调\n不要再调成蓝色调\n生成");
        Case("preserve-original","整体改成蓝色调\n不要再把画面调成蓝色调\n生成");
        Case("preserve-original","整体改成青橙色调\n不要再用青橙色调了\n生成");
        Case("preserve-original","整体改成蓝色调\n恢复原图色彩\n生成");
        Case("creative-lighting","整体改成蓝色调\n取消蓝色调，改为暖光\n生成");
        Case("creative-lighting","暖光\n整体改成蓝色调\n取消蓝色调\n生成");
        Case("creative-lighting","整体改成蓝色调\n不要更改产品位置\n生成");
        Case("creative-lighting","保持原图色彩\n整体改成青橙色调\n生成");
        Case("preserve-original","Change the whole image to a blue tone\nCancel blue tone\nGenerate");
        if(args.Length==0){
            // Existing chronological, frozen-request and sibling-branch tests
            // exercise the same compiled production implementation.
            typeof(ColorMatchIntentTests).GetMethod("Main",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
        }
        Console.WriteLine("FOCUSED TOTAL "+passed+" PASS / "+failed+" FAIL");
        if(failed>0)Environment.ExitCode=1;
    }
}
