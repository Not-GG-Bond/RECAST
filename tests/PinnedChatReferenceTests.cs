using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PSAICanvas;

class PinnedChatReferenceTests {
    static int checks;
    static void Check(bool value,string text){if(!value)throw new Exception(text);checks++;Console.WriteLine("PASS: "+text);}
    static Dictionary<string,object> Obj(object value){return Json.Object(Json.Encode(value));}
    static Dictionary<string,object>[] Items(object value,string key){return Json.Array(Obj(value),key).Cast<Dictionary<string,object>>().ToArray();}
    static void Reject(Action action,string text){bool rejected=false;try{action();}catch(Exception){rejected=true;}Check(rejected,text);}
    static async Task RejectAsync(Func<Task> action,string text){bool rejected=false;try{await action();}catch(Exception){rejected=true;}Check(rejected,text);}
    static async Task Done(CodexChatSession session){for(int i=0;session.Busy && i<400;i++)await Task.Delay(10);Check(!session.Busy,"Mock turn completes");}
    static string LastReply(CodexChatSession session){return Items(session.View(),"messages").Last(m=>Json.Str(m,"role")=="assistant")["id"].ToString();}
    static object ImageData(string folder,string name){return new Dictionary<string,object>{{"name",name},{"dataUrl",ApiClient.DataUrl(File.ReadAllBytes(Path.Combine(folder,"chat-attachments",name)))}};}
    static bool IsOriginal(object reference,string folder,string name){return Json.Str(Obj(reference),"dataUrl")==ApiClient.DataUrl(File.ReadAllBytes(Path.Combine(folder,"chat-attachments",name)));}
    static void Main(string[] args){Console.OutputEncoding=Encoding.UTF8;try{Run(args).GetAwaiter().GetResult();}catch(Exception ex){Console.WriteLine(ex.Message);Environment.Exit(1);}}
    static async Task Run(string[] args){
        string folder=args[0],attachments=Path.Combine(folder,"chat-attachments");Directory.CreateDirectory(attachments);
        string[] names={"scene.png","card.png","angle.png","target.png","next-scene.png","next-angle.png","next-target.png"};
        for(int i=0;i<names.Length;i++)using(var image=new Bitmap(100+i,80))using(var graphics=Graphics.FromImage(image)){graphics.Clear(Color.FromArgb(20+i*25,60,140));image.Save(Path.Combine(attachments,names[i]),ImageFormat.Png);}
        var history=new object[]{
            new{id="first",role="user",text="只垫图1+图3。图2是产品卡（固定垫图）。图4是需要的画面",images=names.Take(4).ToArray(),imageFiles=names.Take(4).ToArray(),imageSources=new[]{"upload","canvas","upload","upload"}},
            new{id="firstReply",role="assistant",text="生图参考：图1、图2、图3\n分析参考：图4\n```text\n以图1为场景，图2核对产品，图3确定角度。\n```"},
            new{id="remember",role="user",text="图2是固定不变的，记住"},new{id="rememberReply",role="assistant",text="记住了。"},
            new{id="broken",role="user",text="下一张，烤架下面的食材跟上一张一样",images=names.Skip(4).ToArray(),imageFiles=names.Skip(4).ToArray()},
            new{id="brokenReply",role="assistant",text="图2是固定产品卡。生图参考：图1、图2\n分析参考：图3\n```text\n使用固定图2的产品。\n```"}
        };
        File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{conversationId="fixed-project",executable=args[1],messages=history}),Encoding.UTF8);
        string correctReply;
        using(var session=new CodexChatSession(folder,action=>action())){
            var fixedImages=Items(session.View(),"fixedReferences");
            Check(fixedImages.Length==1 && Json.Str(fixedImages[0],"mentionId")=="2" && Json.Str(fixedImages[0],"referenceFile")=="card.png","Legacy text pins the actual original product card at slot 2");
            Reject(()=>session.Transfer("brokenReply",""),"Reported legacy three-image reply is blocked before sending a substituted card");
            Check(session.Transfer("firstReply","").References.Length==3,"Earlier correctly mapped reply remains usable");
            await session.Connect();
            await RejectAsync(()=>session.Send("stale","",new object[0],null,null,"old-version"),"A stale frontend pin version cannot silently change attachment numbers");
            await session.Send("按正确图号重新写。只垫图1+图3。图4仅用于分析","",new object[0]);await Done(session);
            var user=Items(session.View(),"messages").Last(m=>Json.Str(m,"role")=="user");
            Check(Json.Array(user,"images").Select(Convert.ToString).SequenceEqual(new[]{"next-scene.png","card.png","next-angle.png","next-target.png"}),"Repair turn resends exact current scene, original card, angle and analysis target in slots 1/2/3/4");
            string log=File.ReadAllText(Path.Combine(folder,"chat-workspace","requests.log"));
            Check(log.Contains("image-labels 图1（参考图）|图2（参考图）|图3（参考图）|图4（参考图）"),"Actual app-server input labels match the corrected four-image order");
            correctReply=LastReply(session);
            var transfer=session.Transfer(correctReply,"图1场景使用图2产品与图3角度。");
            Check(transfer.References.Length==3 && IsOriginal(transfer.References[1],folder,"card.png") && IsOriginal(transfer.References[2],folder,"next-angle.png"),"Direct Generate carries byte-identical fixed card plus angle and excludes analysis target");
            Check(session.Transfer(correctReply,"生图参考：无").References.Length==0,"Explicit no-reference generation overrides automatic fixed inclusion for this action");
            var incoming=names.Skip(4).Select(name=>ImageData(folder,name)).ToArray();
            ((Dictionary<string,object>)incoming[0])["source"]="canvas";
            await session.Send("下一张。只垫图1+图3。图4仅用于分析","",incoming);await Done(session);
            user=Items(session.View(),"messages").Last(m=>Json.Str(m,"role")=="user");
            Check(Json.Array(user,"images").Select(Convert.ToString).SequenceEqual(new[]{"next-scene.png","card.png","next-angle.png","next-target.png"}),"New three-image upload reserves slot 2 and sends the real original card as fourth actual attachment");
            correctReply=LastReply(session);
            var newTransfer=session.Transfer(correctReply,"生图参考：图1、图3");
            Check(newTransfer.References.Length==3 && IsOriginal(newTransfer.References[1],folder,"card.png"),"Subsequent image groups keep the same fixed original in generation");
            Check(Json.Str(Obj(newTransfer.References[0]),"source")=="canvas" && Json.Str(Obj(newTransfer.References[1]),"source")=="upload","A fixed old canvas snapshot stays static while only the new scene is the current canvas");
            await session.Send("再自然一点","",new object[0]);await Done(session);
            user=Items(session.View(),"messages").Last(m=>Json.Str(m,"role")=="user");
            Check(Json.Array(user,"images").Length==0,"Normal text follow-ups reuse context without retransmitting image bytes");
            Check(session.Transfer(LastReply(session),"生图参考：图1、图3").References.Length==3,"Text-only follow-up retains the exact full resolved generation group");
            string conversation=session.ConversationId;session.NewConversation();Check(Items(session.View(),"fixedReferences").Length==0,"New conversation never inherits another project's fixed card");
            session.SwitchConversation(conversation);Check(Items(session.View(),"fixedReferences").Length==1,"Switching back restores the project's fixed file binding");
        }
        using(var session=new CodexChatSession(folder,action=>action())){
            Check(Items(session.View(),"fixedReferences").Length==1,"Restart preserves the fixed original independently of model memory");
            var fixedImage=Items(session.View(),"fixedReferences")[0];string file=Json.Str(fixedImage,"referenceFile");
            string name;Check(session.PreviewFixedReference(file,out name)==ApiClient.DataUrl(File.ReadAllBytes(Path.Combine(attachments,"card.png"))),"Fixed thumbnail opens the full original, not its 192px preview");
            Reject(()=>session.PreviewFixedReference("../chat.json",out name),"Fixed preview cannot load files outside this conversation's pinned originals");
            Reject(()=>session.UnpinReference(2,"other.png"),"A stale unpin action cannot remove a different original");
            session.UnpinReference(2,file);Check(Items(session.View(),"fixedReferences").Length==0,"Explicit unpin removes the reserved number");
            Check(IsOriginal(session.Transfer(correctReply,"生图参考：图1、图3").References[1],folder,"card.png"),"Unpinning now never rewrites a historical reply's reference snapshot");
            await session.Connect();await session.Send("新图组","",names.Skip(4).Select(n=>ImageData(folder,n)).ToArray());await Done(session);
            userCheck(session,3,"After unpin, new uploads use ordinary contiguous numbering without an extra card");
            await session.Send("固定图2","",new object[0]);await Done(session);Check(Items(session.View(),"fixedReferences").Length==1,"Short explicit pin command binds the current original");
            await session.Send("取消固定图2","",new object[0]);await Done(session);Check(Items(session.View(),"fixedReferences").Length==0,"Natural unpin command is never reinterpreted as a positive pin");
            await session.Send("固定图2","",new object[0]);await Done(session);
            string missing=Path.Combine(attachments,Json.Str(Items(session.View(),"fixedReferences")[0],"referenceFile"));File.Move(missing,missing+".saved");
            try{await RejectAsync(()=>session.Send("missing-card-must-not-run","",new object[0]),"Missing fixed original blocks even a text-only model request");Check(!File.ReadAllText(Path.Combine(folder,"chat-workspace","requests.log")).Contains("missing-card-must-not-run"),"Missing card never reaches turn/start or silently substitutes a thumbnail");}finally{File.Move(missing+".saved",missing);}
            await RejectAsync(()=>session.Send("固定图9","",new object[0]),"Pinning a nonexistent slot fails before model generation");
        }
        Check(ChatGenerationContent.PinDirectives("图2不是固定不变的").All(d=>!d.Pinned),"Negated fixed-card statement cannot create a binding");
        Check(ChatGenerationContent.PinDirectives("不要把图2当作固定产品卡").All(d=>!d.Pinned),"Negative request about a product card cannot pin it");
        Check(ChatGenerationContent.References(5,"",new string[0],"",new[]{5},new[]{1,5}).SequenceEqual(new[]{1,5}),"Sparse fixed slots preserve their labels without inventing missing images");
        Reject(()=>ChatGenerationContent.References(5,"生图参考：图4",new string[0],"",new[]{5},new[]{1,5}),"An explicit reference to an empty reserved gap is rejected");
        Console.WriteLine("RESULT: "+checks+" PASS / 0 FAIL");
    }
    static void userCheck(CodexChatSession session,int count,string label){var user=Items(session.View(),"messages").Last(m=>Json.Str(m,"role")=="user");Check(Json.Array(user,"images").Length==count && Json.Array(user,"imageNumbers").Select(Convert.ToInt32).SequenceEqual(Enumerable.Range(1,count)),label);}
}
