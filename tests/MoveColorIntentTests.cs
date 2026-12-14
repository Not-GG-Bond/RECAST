using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class MoveColorIntentTests {
    static int passed;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);passed++;}
    static byte[] Png(Color color,int maskX=-1){
        using(var bitmap=new Bitmap(40,30))using(var g=Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){
            g.Clear(color);if(maskX>=0)g.FillRectangle(Brushes.White,maskX,8,8,8);
            bitmap.Save(stream,ImageFormat.Png);return stream.ToArray();
        }
    }
    static MoveRepairFrame Frame(bool before){
        return new MoveRepairFrame{photoshopSession="synthetic/1",documentId=7,layerId=before?2:3,width=40,height=30,historyId=before?"100":"105",png=Png(before?Color.Gray:Color.DarkGray),target=new Dictionary<string,object>{{"docId",7},{"docName","synthetic.psd"}}};
    }
    static async Task Run(string folder){
        string[,] cases={
            {"","preserve-original"},
            {"清理抠图残边","preserve-original"},
            {"保持原图颜色","preserve-original"},
            {"不要变暖，保持白平衡","preserve-original"},
            {"改成暖光厨房，保持产品位置","creative-lighting"},
            {"整体改成蓝色调","creative-lighting"},
            {"整体改成青橙色调，保持产品形状","creative-lighting"}
        };
        for(int i=0;i<cases.GetLength(0);i++){
            string user=cases[i,0];var session=MoveRepairSession.Begin(folder,Frame(true));
            var work=await session.Prepare(Frame(false),new MoveRepairEvidence{operationId=Guid.NewGuid().ToString("N"),beforeHistoryId="100",afterHistoryId="105",generateRequested=true},new Dictionary<string,object>(),
                (images,token)=>Task.FromResult(new MoveRepairAnalysis{matched=true,source="左侧原位置",destination="右侧新位置",instruction="依据场景匹配色温与曝光，融合接触阴影。",sourceMask=Png(Color.Black,3),destinationMask=Png(Color.Black,26)}),()=>true,CancellationToken.None,2,user);
            var data=new Dictionary<string,object>{{"prompt",user},{"colorIntentUserRequest","全图暖光"},{"references",new object[0]}};
            var request=MoveRepairGeneration.Request(data,work,new ReferenceInput[0]);
            Check(Json.Str(request,"prompt").Contains("匹配色温与曝光") && work.count==2,"real prepared move retains analysis prompt and two slots: "+i);
            Check(Json.Str(request,"colorIntentUserRequest")==user && Json.Str(data,"colorIntentUserRequest")=="全图暖光","request freezes original user text without mutating caller: "+i);
            data["prompt"]="整体改成紫色调";
            var plan=new GenerationPlan();plan.ConfigureRequestColorIntent(request,Json.Str(request,"prompt"),false,true);
            Check(plan.colorMatchIntent==cases[i,1],"prepared request uses frozen user intent, not analysis/later input: "+i+" "+cases[i,1]);
            Check(!session.Read().submissionStarted,"classification submits no model request: "+i);
        }
        foreach(object invalid in new object[]{null,17,new Dictionary<string,object>()}){
            var request=new Dictionary<string,object>();if(invalid!=null)request["colorIntentUserRequest"]=invalid;
            var plan=new GenerationPlan();plan.ConfigureRequestColorIntent(request,"全图暖光",false,true);
            Check(plan.colorMatchIntent=="unverified-intent","missing/malformed move proof never borrows internal prompt: "+(invalid==null?"missing":invalid.GetType().Name));
        }
        var p=new GenerationPlan();
        p.ConfigureRequestColorIntent(new Dictionary<string,object>{{"colorIntentUserRequest","全图暖光"}},"只增加鸡蛋",false,false);
        Check(p.colorMatchIntent=="preserve-original","ordinary generation ignores injected special-path intent");
        p.ConfigureRequestColorIntent(new Dictionary<string,object>{{"colorIntentUserRequest",""}},"全图暖光",true,false);
        Check(p.colorMatchIntent=="unverified-intent","legacy/empty creation remains unverified");
        p.ConfigureRequestColorIntent(new Dictionary<string,object>{{"colorIntentUserRequest","整体改成暖光\n恢复原图颜色\n生成"}},"全图暖光",true,false);
        Check(p.colorMatchIntent=="preserve-original","creation chronological withdrawal contract remains unchanged");
        p.ConfigureRequestColorIntent(new Dictionary<string,object>{{"colorIntentUserRequest","整体改成青橙色调\n生成"}},"保持原色",true,false);
        Check(p.colorMatchIntent=="creative-lighting","creation retains valid original intent independently of internal prompt");
        string production=File.ReadAllText("host/CreationGeneration.cs");
        Check(production.Contains("plan.ConfigureRequestColorIntent(data,instruction,creationId.Length>0,moveRepair)"),"real RunGeneration uses the exercised intent boundary");
        Console.WriteLine("TOTAL "+passed+" PASS; actual Prepare/Request/plan, synthetic PNG only; no PS, windows, accounts or network.");
    }
    static void Main(string[] args){
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        string folder=Path.Combine(args[0],"synthetic-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try{Run(folder).GetAwaiter().GetResult();}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
    }
}
