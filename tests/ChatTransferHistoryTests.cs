using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using PSAICanvas;

class ChatTransferHistoryTests {
    static int checks;
    static void Check(bool value,string text){if(!value)throw new Exception(text);checks++;Console.WriteLine("PASS: "+text);}
    static void Reject(Action action,string text){bool rejected=false;try{action();}catch{rejected=true;}Check(rejected,text);}
    static Dictionary<string,object> AsObject(object value){return Json.Object(Json.Encode(value));}
    static string ImageFile(string folder,string name,Color color){using(var bitmap=new Bitmap(420,300))using(var graphics=Graphics.FromImage(bitmap)){graphics.Clear(color);bitmap.Save(Path.Combine(folder,name),ImageFormat.Png);}return name;}
    static void Main(string[] args){
        string folder=Path.GetFullPath(args[0]),attachments=Path.Combine(folder,"chat-attachments");Directory.CreateDirectory(attachments);
        var files=new[]{ImageFile(attachments,"one.png",Color.Red),ImageFile(attachments,"two.png",Color.Blue),ImageFile(attachments,"three.png",Color.Green),ImageFile(attachments,"four.png",Color.Gold)};
        var messages=new object[]{
            new{id="userA",role="user",text="使用图1、图2、图3、图4",images=files,imageFiles=files,imageSources=new[]{"canvas","upload","upload","upload"}},
            new{id="replyA",role="assistant",text="完整提示词 图1 图2 图3 图4"},
            new{id="followup",role="user",text="再自然一点"},new{id="replyA2",role="assistant",text="后续提示词"},
            new{id="choice",role="user",text="只垫图1+图3。图2是产品卡（固定垫图）。图4是需要的画面"},
            new{id="chosenReply",role="assistant",text="画面理解：图4的动作转为文字。\n\n垫图：**本次选择图1＋图3，图2沿用固定产品卡设置。**图4仅用于分析，相关画面要求已转成文字。\n\n可直接复制的画面提示词：\n\n```text\n银色不锈钢烤盘，双手戴隔热手套从烤箱取出，保持产品结构与场景光影。\n```"},
            new{id="choice2",role="user",text="这次只使用图1、图3；不垫图2。"},
            new{id="chosenReply2",role="assistant",text="生图参考：图1、图3\n分析参考：图2、图4\n\n```text\n以图1为底图，采用@参考图3的产品，保持图1的光照。\n```"},
            new{id="future",role="user",text="取消所有固定参考图。另一组图",images=new[]{files[3]},imageFiles=new[]{files[3]}},new{id="replyB",role="assistant",text="新图的提示词"}
        };
        File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{conversationId="existing-conversation",threadId="thread-A",messages=messages}));
        using(var session=new CodexChatSession(folder,action=>action())){
            var transfer=session.Transfer("replyA","");Check(transfer.References.Length==4 && transfer.Prompt.StartsWith("完整提示词"),"Historical reply resolves its four preceding images, excluding later conversation images");
            for(int i=0;i<4;i++){
                var image=AsObject(transfer.References[i]);byte[] original=File.ReadAllBytes(Path.Combine(attachments,files[i]));
                Check(Json.Str(image,"dataUrl")==ApiClient.DataUrl(original) && Json.Str(image,"width")=="420" && Json.Str(image,"height")=="300" && Json.Str(image,"mentionId")== (i+1).ToString(),"Image "+(i+1)+" retains original bytes, full dimensions and displayed number");
            }
            Check(Json.Str(AsObject(transfer.References[0]),"source")=="canvas" && Json.Str(AsObject(transfer.References[3]),"role")=="auto","Canvas identity and prompt-controlled roles survive transfer");
            Check(session.Transfer("replyA2","selected prompt").References.Length==4 && session.Transfer("replyA2","selected prompt").Prompt=="selected prompt","Text-only follow-up and selected reply text retain their associated image group");
            Check(session.Transfer("replyB","").References.Length==1 && Json.Str(AsObject(session.Transfer("replyB","").References[0]),"name")=="four.png","A later image group replaces the earlier group only for its own reply");
            var chosen=session.Transfer("chosenReply","");
            Check(chosen.Prompt=="银色不锈钢烤盘，双手戴隔热手套从烤箱取出，保持产品结构与场景光影。","Reported screenshot: transfer extracts only the formal code-block prompt, excluding understanding and padding commentary");
            Check(chosen.References.Length==3 && chosen.References.Select(r=>Json.Str(AsObject(r),"name")).SequenceEqual(files.Take(3)),"Reported screenshot: images 1 and 3 plus fixed product card 2 transfer; analysis-only image 4 is excluded");
            File.Move(Path.Combine(attachments,"four.png"),Path.Combine(attachments,"four.saved"));
            Check(session.Transfer("chosenReply","").References.Length==3,"Missing analysis-only original does not block generation or cause an unwanted upload");
            File.Move(Path.Combine(attachments,"four.saved"),Path.Combine(attachments,"four.png"));
            var renumbered=session.Transfer("chosenReply2","");
            Check(renumbered.References.Length==2 && Json.Str(AsObject(renumbered.References[1]),"name")=="three.png" && Json.Str(AsObject(renumbered.References[1]),"mentionId")=="2","A later explicit selection removes the fixed card and renumbers remaining original images contiguously");
            Check(renumbered.Prompt=="以图1为底图，采用@参考图2的产品，保持图1的光照。","Filtering references remaps natural and @ image labels in the final prompt in one pass");
            Reject(()=>session.Transfer("chosenReply2","使用图4的动作"),"Selecting text that still references an excluded image blocks transfer instead of silently binding the wrong image");
            File.Move(Path.Combine(attachments,"two.png"),Path.Combine(attachments,"two.saved"));
            Reject(()=>session.Transfer("replyA",""),"Missing original image blocks the whole transfer instead of generating with omitted references");
            File.Move(Path.Combine(attachments,"two.saved"),Path.Combine(attachments,"two.png"));
            string imageUrl=ApiClient.DataUrl(File.ReadAllBytes(Path.Combine(attachments,files[0])));
            var draftImages=new object[]{new Dictionary<string,object>{{"name","draft-A.png"},{"dataUrl",imageUrl},{"source","canvas"},{"width",420},{"height",300}}};
            session.SetDraft("未发送 图1");session.SetDraftImages(draftImages);string first=session.ConversationId;
            session.NewConversation();string second=session.ConversationId;
            Check(first!=second && Json.Array(AsObject(session.View()),"conversations").Length==2,"New conversation archives the previous conversation and lists both selectable entries");
            session.SetDraft("第二段草稿");session.SwitchConversation(first);var restored=AsObject(session.View(true));
            Check(Json.Str(restored,"draft")=="未发送 图1" && Json.Array(restored,"draftImages").Length==1 && Json.Array(restored,"messages").Length==messages.Length,"Switch restores transcript, text draft and unsent image draft together");
            Check(Json.Array(AsObject(session.View()),"draftImages").Length==0,"Normal streaming updates do not retransmit full draft image data");
            session.SwitchConversation(second);Check(Json.Str(AsObject(session.View()),"draft")=="第二段草稿" && Json.Array(AsObject(session.View(true)),"draftImages").Length==0,"Each conversation has an independent draft and image list");
            Reject(()=>session.SwitchConversation("../chat"),"Conversation identifiers cannot traverse outside the history directory");
            File.WriteAllText(Path.Combine(folder,"chat-history","broken.json"),"null");Reject(()=>session.SwitchConversation("broken"),"Invalid history leaves the current conversation intact");
            Check(session.ConversationId==second && Json.Str(AsObject(session.View()),"draft")=="第二段草稿","Rejected switches retain the exact active conversation and draft");
            session.SwitchConversation(first);
        }
        using(var restored=new CodexChatSession(folder,action=>action())){
            Check(restored.ConversationId=="existing-conversation" && Json.Array(AsObject(restored.View(true)),"draftImages").Length==1 && restored.Transfer("replyA","").References.Length==4,"Restart preserves active conversation, full original references and unsent image draft");
            File.WriteAllText(Path.Combine(folder,"chat-history","legacy-format.json"),Json.Encode(new{threadId="legacy-thread",draft="旧版草稿",messages=messages}));
            restored.SwitchConversation("legacy-format");Check(restored.ConversationId=="legacy-format" && Json.Str(AsObject(restored.View()),"draft")=="旧版草稿","Existing pre-sidebar history remains selectable without a conversation ID field");
        }
        ContentCases();
        Console.WriteLine("RESULT: "+checks+" PASS / 0 FAIL");
    }
    static void ContentCases(){
        Check(ChatGenerationContent.Prompt("解释\n```text\n正式提示词\n```\n补充分析","")=="正式提示词","Formal prompt extraction excludes explanation before and after the block");
        Check(ChatGenerationContent.Prompt("解释\n~~~prompt\n保留结构\n~~~","")=="保留结构","Tilde-fenced prompt is supported");
        Check(ChatGenerationContent.Prompt("分析\n最终提示词：保持产品身份","")=="保持产品身份","Labeled prompt without a code fence omits the analysis prefix");
        Check(ChatGenerationContent.Prompt("普通回复","")=="普通回复" && ChatGenerationContent.Prompt("```text\n整段\n```","  选中文字  ")=="选中文字","Plain reply compatibility and explicit selection are preserved");
        Reject(()=>ChatGenerationContent.Prompt("```text\n方案一\n```\n```text\n方案二\n```",""),"Multiple independent prompts require the user to select a specific one");
        Check(ChatGenerationContent.Prompt("```json\n{}\n```\n```text\n真实提示词\n```","")=="真实提示词","Non-prompt JSON blocks are not submitted as generation instructions");
        Check(ChatGenerationContent.References(4,"图4的动作作为文字描述",new string[0],"").SequenceEqual(new[]{1,2,3,4}),"A descriptive mention alone does not silently remove other reference images");
        Check(ChatGenerationContent.References(4,"生图参考：图1、图3\n分析参考：图2、图4",new string[0],"").SequenceEqual(new[]{1,3}),"Explicit generation and analysis lists are honored");
        Check(ChatGenerationContent.References(4,"图4仅用于分析",new[]{"只垫图1+图3。图2是产品卡（固定垫图）。"},"").SequenceEqual(new[]{1,2,3}),"User selection and fixed product card are combined before analysis images are removed");
        Check(ChatGenerationContent.References(4,"生图参考：图1、图2、图3、图4",new[]{"只垫图1+图3"},"").SequenceEqual(new[]{1,3}),"Assistant cannot broaden the user's explicit padding selection");
        Check(ChatGenerationContent.References(4,"",new[]{"不垫图4"},"").SequenceEqual(new[]{1,2,3}),"Excluding image 4 does not accidentally exclude every attached image");
        Check(ChatGenerationContent.References(4,"",new[]{"不使用参考图4"},"").SequenceEqual(new[]{1,2,3}),"A numbered reference exclusion differs from no reference images");
        Check(ChatGenerationContent.References(4,"",new[]{"不要垫图4"},"").SequenceEqual(new[]{1,2,3}),"Natural negative padding instruction is honored");
        Check(ChatGenerationContent.References(4,"生图参考：无\n分析参考：图1、图2、图3、图4",new string[0],"").Length==0,"Explicit no-reference declaration produces an empty transfer to clear old taskbar references");
        Check(ChatGenerationContent.References(4,"",new[]{"只使用图1、3"},"").SequenceEqual(new[]{1,3}),"Repeated image prefix is optional within an explicit numbered list");
        Check(ChatGenerationContent.References(4,"",new[]{"只使用图１＋图３"},"").SequenceEqual(new[]{1,3}),"Fullwidth numbers and plus signs match the correct original images");
        Check(ChatGenerationContent.References(4,"生图参考：图1、图2、图3",new string[0],"只使用图3").SequenceEqual(new[]{3}),"Explicit selected-text declaration can narrow the final transfer");
        Reject(()=>ChatGenerationContent.References(4,"生图参考：图5",new string[0],""),"Out-of-range generation declaration is rejected before any image is submitted");
        Check(ChatGenerationContent.Remap("图10与图1、@参考图3",new[]{1,3,10},10)=="图3与图1、@参考图2","Reference renumbering is simultaneous and does not corrupt image 10 through image 1 prefix matching");
        Reject(()=>ChatGenerationContent.Remap("图4",new[]{1,3},4),"Prompt containing an excluded image number is rejected");
    }
}
