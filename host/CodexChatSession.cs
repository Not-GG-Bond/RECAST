using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PSAICanvas {
public sealed class ChatMessage {
    public string id {get;set;}
    public string role {get;set;}
    public string creationRequest {get;set;}
    public string creationScene {get;set;}
    public string creationVersion {get;set;}
    public string text {get;set;}
    public string[] images {get;set;}
    public string[] imageFiles {get;set;}
    public string[] imageSources {get;set;}
    public string[] skills {get;set;}
    public int[] imageNumbers {get;set;}
    public ChatReference[] referenceContext {get;set;}
    public ChatTurnActivity activity {get;set;}
}
public sealed partial class CodexChatSession : IDisposable {
    readonly string folder,cwd;
    readonly Action<Action> dispatch;
    readonly Func<CodexRpc> factory;
    CodexRpc rpc;
    Task connecting,skillsLoading;
    ChatSkill[] skills=new ChatSkill[0];
    string selectedSkill="",skillsError="";
    bool skillsStale=true;
    string threadId="",turnId="",model="",effort="",executable="",status="正在连接本机 Codex…",draft="";
    string savedPromptOptions="";
    bool resumed,busy,stopping,disposed,connected,interruptSent;
    readonly List<ChatMessage> messages=new List<ChatMessage>();
    readonly Dictionary<string,object> previewCache=new Dictionary<string,object>();
    object[] models=new object[0];
    public event Action Changed;
    public bool Busy {get{return busy;}}
    public string Executable {get{return executable;}}
    const string Instructions="你是 Photoshop RECAST 中的 Codex 对话助手。使用用户的语言正常交流，协助创意构思、图片分析、修图建议和提示词编写。用户选用技能时，遵循随消息注入的技能正文，完成其中的对话、分析和提示词任务。这里只提供对话，不执行命令、不读写其他文件、不调用工具、不操作 Photoshop。技能要求外部操作或未提供的引用材料时，如实说明当前限制，不声称已执行或已阅读。仅依据用户明确附上的图片分析图像。标为当前 PS 画面快照的附图是用户点击按钮时捕获的画面；未附快照时不声称看到了当前 PS 画面，也不声称实时看到后续修改。用户要求生图提示词时，给出可直接使用的完整提示词。不要自动生成图片。";
    public CodexChatSession(string dataFolder,Action<Action> dispatcher,Func<CodexRpc> rpcFactory=null) {
        folder=dataFolder;cwd=Path.Combine(folder,"chat-workspace");dispatch=dispatcher;factory=rpcFactory??(()=>new CodexRpc());Directory.CreateDirectory(cwd);
        try {
            string path=Path.Combine(folder,"chat.json");
            if(File.Exists(path)) {
                var saved=Json.Object(File.ReadAllText(path));threadId=Json.Str(saved,"threadId");model=Json.Str(saved,"model");effort=Json.Str(saved,"effort");executable=Json.Str(saved,"executable");draft=Json.Str(saved,"draft");selectedSkill=Json.Str(saved,"selectedSkill");
                messages.AddRange(ReadMessages(saved));
                LoadReferenceContext(saved);
                string storedId=Json.Str(saved,"conversationId");if(ValidConversationId(storedId))conversationId=storedId;
                conversationUpdated=Json.Str(saved,"updatedAt",File.GetLastWriteTimeUtc(path).ToString("o"));
                try{draftImages=LoadDraftImages(conversationId);}catch{status="对话草稿附图无法读取；聊天记录仍保留。";}
            }
        }catch{status="聊天记录无法读取；可开始新对话。";}
        LoadSkillMenu();NormalizeMenuSelection();
        if(!File.Exists(executable))executable=CodexRpc.FindExecutable();
    }
    object[] Previews(ChatMessage message) {
        var result=new List<object>();int index=0;
        foreach(string name in (message.imageFiles??new string[0])) {
            try {
                if(Path.GetFileName(name)!=name)continue;
                string file=Path.Combine(folder,"chat-attachments",name);
                if(File.Exists(file) && new FileInfo(file).Length<=12*1024*1024) {
                    string mime=name.EndsWith(".png",StringComparison.OrdinalIgnoreCase)?"image/png":name.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase)?"image/jpeg":name.EndsWith(".webp",StringComparison.OrdinalIgnoreCase)?"image/webp":null;
                    if(mime!=null) {
                        object preview;
                        if(!previewCache.TryGetValue(name,out preview)) {
                            using(var source=Image.FromFile(file)) {
                                double scale=Math.Min(1,192.0/Math.Max(source.Width,source.Height));
                                using(var bitmap=new Bitmap(Math.Max(1,(int)(source.Width*scale)),Math.Max(1,(int)(source.Height*scale))))
                                using(var graphics=Graphics.FromImage(bitmap))
                                using(var output=new MemoryStream()) {
                                    graphics.DrawImage(source,0,0,bitmap.Width,bitmap.Height);bitmap.Save(output,ImageFormat.Png);
                                    preview=new{name=message.images!=null && index<message.images.Length?message.images[index]:"图片",dataUrl="data:image/png;base64,"+Convert.ToBase64String(output.ToArray())};previewCache[name]=preview;
                                }
                            }
                        }
                        result.Add(preview);
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(OutOfMemoryException){}
            index++;
        }
        return result.ToArray();
    }
    public object View(bool includeDraftImages=false) {return new{conversationId=conversationId,conversations=ConversationList(),removedConversations=ConversationList(true),navigationError=navigationError,draftImages=includeDraftImages?draftImages:null,fixedReferences=FixedReferencePreviews(),referenceVersion=ReferenceVersion(),connected=connected,connecting=connecting!=null,busy=busy,stopping=stopping,status=status,models=models,model=model,effort=effort,skills=MenuSkills(),availableSkills=skills,selectedSkill=selectedSkill,skillsLoading=skillsLoading!=null,skillsError=skillsError,messages=messages.Select(m=>new{id=m.id,role=m.role,text=m.text,images=m.images,imageNumbers=m.imageNumbers,skills=m.skills,activity=m.activity,creationRequest=m.creationRequest,creationScene=m.creationScene,creationVersion=m.creationVersion,previews=Previews(m)}).ToArray(),draft=draft,executable=executable};}
    void Update(string text=null) {if(disposed)return;if(text!=null)status=text;var handler=Changed;if(handler!=null)handler();}
    public void Save() {
        if(activeActivity!=null)activeActivity.durationMs=activityClock.ElapsedMilliseconds;
        conversationUpdated=DateTime.UtcNow.ToString("o");WriteJson(Path.Combine(folder,"chat.json"),SavedConversation());
        string promptOptions=Json.Encode(new{model=model,effort=effort,executable=executable});
        if(promptOptions!=savedPromptOptions){CodexPromptPreferences.Save(folder,model,effort,executable);savedPromptOptions=promptOptions;}
    }
    public void SetDraft(string text){draft=text.Length>32000?text.Substring(0,32000):text;Save();}
    public Task Connect() {
        if(connecting!=null)return connecting;
        if(connected && rpc!=null && rpc.Running)return Task.FromResult(true);
        var operation=ConnectCore();connecting=operation.IsCompleted?null:operation;return operation;
    }
    async Task ConnectCore() {
        try {
            connected=false;resumed=false;Update("正在连接本机 Codex…");
            if(rpc!=null)rpc.Dispose();var own=factory();rpc=own;
            own.Notification+=(method,data)=>dispatch(()=>{if(!disposed && rpc==own)Notify(method,data);});
            own.Disconnected+=error=>dispatch(()=>{if(disposed || rpc!=own)return;ActivityEntry("disconnect","error",error);FinishActivity("failed");connected=false;busy=false;turnId="";stopping=false;Update(error);Save();});
            await own.Start(executable,cwd);
            var account=await own.Call("account/read",new{refreshToken=false});
            if(CodexRpc.GetObject(account,"account")==null && Json.Bool(account,"requiresOpenaiAuth"))throw new Exception("请先在本机 Codex 中登录，然后点击「重新连接」。");
            var available=new List<object>();string cursor=null;
            do{var result=await own.Call("model/list",new{limit=100,cursor=cursor,includeHidden=false});available.AddRange(Json.Array(result,"data"));cursor=Json.Str(result,"nextCursor");}while(!string.IsNullOrEmpty(cursor) && available.Count<500);
            models=available.ToArray();
            NormalizeModel();connected=true;skillsStale=true;await RefreshSkills();Update("已连接本机 Codex · 可连续对话");Save();
        }catch(Exception ex){connected=false;Update(ex.Message);throw;}
        finally{connecting=null;Update();}
    }
    public Task RefreshSkills() {
        if(skillsLoading!=null)return skillsLoading;
        if(!connected)throw new Exception("请先连接本机 Codex。");
        var operation=LoadSkills();skillsLoading=operation.IsCompleted?null:operation;Update();return operation;
    }
    async Task LoadSkills() {
        var own=rpc;
        try {
            var response=await own.Call("skills/list",new{cwds=new[]{cwd},forceReload=true});
            if(disposed || rpc!=own)return;
            skills=CodexChatSkills.Catalog(response);skillsStale=false;
            int errors=Json.Array(response,"data").OfType<Dictionary<string,object>>().Sum(g=>Json.Array(g,"errors").Length);
            skillsError=errors>0?"部分技能未能加载，可在 Codex 中检查后刷新。":"";
        }catch(Exception ex){if(!disposed && rpc==own){skillsStale=true;skillsError="技能列表读取失败："+ex.Message;}}
        finally{skillsLoading=null;Update();}
    }
    public void SetSkill(string path) {
        if(busy)throw new Exception("请在当前回复结束后切换技能。");
        if(path.Length>0 && !MenuSkills().Any(s=>s.path==path))throw new Exception("技能未加入菜单或已不可用，请先添加技能。");
        selectedSkill=path;Save();Update();
    }
    Dictionary<string,object> SelectedModel() {return models.OfType<Dictionary<string,object>>().FirstOrDefault(m=>Json.Str(m,"model")==model)??new Dictionary<string,object>();}
    void NormalizeModel(){
        if(!models.OfType<Dictionary<string,object>>().Any(m=>Json.Str(m,"model")==model)){
            var selected=models.OfType<Dictionary<string,object>>().FirstOrDefault(m=>Json.Bool(m,"isDefault"))??models.OfType<Dictionary<string,object>>().FirstOrDefault();
            model=selected==null?"":Json.Str(selected,"model");
        }
        NormalizeEffort();
    }
    string[] Efforts() {return Json.Array(SelectedModel(),"supportedReasoningEfforts").OfType<Dictionary<string,object>>().Select(e=>Json.Str(e,"reasoningEffort")).Where(e=>e.Length>0).ToArray();}
    void NormalizeEffort() {
        var supported=Efforts();if(supported.Contains(effort))return;
        string suggested=Json.Str(SelectedModel(),"defaultReasoningEffort");effort=supported.Contains(suggested)?suggested:supported.FirstOrDefault()??"";
    }
    public void SetOptions(string selectedModel,string selectedEffort) {
        if(busy)throw new Exception("请在当前回复完成后更改模型和推理强度。");
        if(!models.OfType<Dictionary<string,object>>().Any(m=>Json.Str(m,"model")==selectedModel))throw new Exception("请选择当前账号可用的模型。");
        string previous=model;model=selectedModel;
        if(!string.IsNullOrEmpty(selectedEffort) && !Efforts().Contains(selectedEffort)){model=previous;throw new Exception("当前模型不支持这个推理强度。");}
        effort=selectedEffort;NormalizeEffort();Save();Update();
    }
    Dictionary<string,object> ThreadParameters() {return new Dictionary<string,object>{{"cwd",cwd},{"approvalPolicy","never"},{"sandbox","read-only"},{"baseInstructions",Instructions},{"developerInstructions","只进行对话；不使用任何工具。附图图号以每轮插件核验的参考图映射及图片前的实际标签为准；固定参考图绑定原文件并保留图号，其余新图顺延。无新附图时继续使用最近一组图，不把新图片自行解释为旧产品卡。提供最终生图提示词时，将完整提示词独立放在一个 text 代码块内，分析和解释放在块外。有附图时，在块外单独写“生图参考：图1、图2”等实际需要发送的完整列表（包含固定垫图），另写“分析参考：图3”等只作分析而不发送的图片；没有生图参考则写“生图参考：无”。仅分析的图片必须将所需画面信息转成文字，不在正式提示词内继续引用该图号。尊重用户指定的垫图范围，不把用户未指定的分析图自行加入生图列表。"},{"model",string.IsNullOrEmpty(model)?null:model}};}
    public async Task Send(string text,string selectedModel,object[] images,string selectedEffort=null,string skillPath=null,string referenceVersion=null,long clickedMs=0) {
        if(clickedMs<=0)clickedMs=NowMs();
        text=text.Trim();if(text.Length==0)throw new Exception("请先输入消息。");if(text.Length>32000)throw new Exception("单条消息最多 32000 字符。");
        if(busy)throw new Exception("请等待当前回复完成，或先停止回复。");
        if(referenceVersion!=null && referenceVersion!=ReferenceVersion())throw new Exception("固定参考图已变化，请核对缩略图和图号后重新发送。");
        if(!connected)await Connect();
        if(busy)throw new Exception("已有回复正在进行。");
        if(disposed)throw new ObjectDisposedException("CodexChatSession");
        if(!string.IsNullOrEmpty(selectedModel) && !models.OfType<Dictionary<string,object>>().Any(m=>Json.Str(m,"model")==selectedModel))throw new Exception("请选择当前账号可用的模型。");
        if(!string.IsNullOrEmpty(selectedEffort)) {
            var selected=models.OfType<Dictionary<string,object>>().FirstOrDefault(m=>Json.Str(m,"model")== (string.IsNullOrEmpty(selectedModel)?model:selectedModel));
            if(selected==null || !Json.Array(selected,"supportedReasoningEfforts").OfType<Dictionary<string,object>>().Any(e=>Json.Str(e,"reasoningEffort")==selectedEffort))throw new Exception("当前模型不支持这个推理强度。");
        }
        string requestedSkill=skillPath??selectedSkill;
        if(requestedSkill.Length>0 && requestedSkill!=selectedSkill)throw new Exception("技能选择已变化，请重新选择后发送。");
        var inputs=new List<object>();var names=new List<string>();var bytes=new List<byte[]>();var canvasImages=new List<bool>();
        long total=0;
        foreach(var raw in images) {
            var image=raw as Dictionary<string,object>;if(image==null)throw new Exception("附图数据无效。");
            string data=Json.Str(image,"dataUrl");byte[] body=ApiClient.ReferenceBytes(data);total+=body.Length;if(total>32*1024*1024)throw new Exception("附图合计不能超过 32 MB。");
            if(body.Length>12*1024*1024)throw new Exception("处理后每张附图不能超过 12 MB。");
            bytes.Add(body);names.Add(Path.GetFileName(Json.Str(image,"name","图片")));canvasImages.Add(Json.Str(image,"source")=="canvas");
        }
        if(images.Length>0) {
            var selected=models.OfType<Dictionary<string,object>>().FirstOrDefault(m=>Json.Str(m,"model")== (string.IsNullOrEmpty(selectedModel)?model:selectedModel));
            if(selected!=null && selected.ContainsKey("inputModalities") && !Json.Array(selected,"inputModalities").Contains("image"))throw new Exception("当前模型不支持图片，请切换支持图片的模型。");
        }
        SetDraftImages(new object[0]);busy=true;stopping=false;interruptSent=false;turnId="";draft="";Update("正在发送…");
        try {
            if(requestedSkill.Length>0 || text.Contains("$")) {
                await RefreshSkills();
                if(skillsStale)throw new Exception(skillsError);
            }
            var invoked=CodexChatSkills.Resolve(skills,requestedSkill,text);
            string markers=string.Join(" ",invoked.Select(s=>"$"+s.name));
            inputs.Add(new{type="text",text=markers.Length>0?markers+"\n"+text:text});
            foreach(var skill in invoked)inputs.Add(new{type="skill",name=skill.name,path=skill.path});
            if(!string.IsNullOrEmpty(selectedModel))model=selectedModel;
            if(selectedEffort!=null)effort=selectedEffort;NormalizeEffort();
            if(!resumed) {
                var parameters=ThreadParameters();string method="thread/start";
                if(threadId.Length>0){parameters["threadId"]=threadId;parameters["excludeTurns"]=true;method="thread/resume";}
                var response=await rpc.Call(method,parameters);var thread=CodexRpc.GetObject(response,"thread");
                if(thread==null || Json.Str(thread,"id").Length==0)throw new Exception("Codex 未返回有效的对话。");
                threadId=Json.Str(thread,"id");resumed=true;
            }
            if(stopping){busy=false;stopping=false;Update("已停止发送");return;}
            string attachments=Path.Combine(folder,"chat-attachments");if(bytes.Count>0)Directory.CreateDirectory(attachments);
            var imageFiles=new List<string>();
            for(int i=0;i<bytes.Count;i++) {
                string file=Path.Combine(attachments,Guid.NewGuid().ToString("N")+(bytes[i][0]==137?".png":bytes[i][0]==255?".jpg":".webp"));
                File.WriteAllBytes(file,bytes[i]);
                imageFiles.Add(Path.GetFileName(file));
            }
            var uploaded=imageFiles.Select((file,i)=>new ChatReference{number=i+1,file=file,name=names[i],source=canvasImages[i]?"canvas":"upload"}).ToArray();
            var context=ApplyReferencePins(uploaded.Length>0?MergeReferences(ApplyReferenceUnpins(referenceContext,text),uploaded):referenceContext,text,true);
            foreach(var reference in context.Where(r=>r.pinned)){
                string path=ReferencePath(reference.file);if(!File.Exists(path) || new FileInfo(path).Length>12L*1024*1024)throw new Exception("固定图"+reference.number+"原图缺失或过大，请重新添加。");
            }
            bool attach=uploaded.Length>0 || referenceMappingMismatch;
            var sent=attach?context:new ChatReference[0];long actualBytes=0;
            foreach(var reference in sent){
                string path=ReferencePath(reference.file);if(!File.Exists(path) || new FileInfo(path).Length>12L*1024*1024)throw new Exception("图"+reference.number+"原图缺失或过大，请重新添加。");
                actualBytes+=new FileInfo(path).Length;if(actualBytes>32L*1024*1024)throw new Exception("包含固定参考图后，附图合计不能超过 32 MB。");
                inputs.Add(new{type="text",text="图"+reference.number+(reference.source=="canvas" && !reference.pinned?"（当前 PS 画面快照）":"（参考图）")});
                inputs.Add(new{type="localImage",path=path});
            }
            string mapping=ReferenceInstructions(context,attach);if(mapping.Length>0)inputs.Add(new{type="text",text=mapping});
            var userMessage=new ChatMessage{id=Guid.NewGuid().ToString("N"),role="user",text=text,images=sent.Select(r=>r.name).ToArray(),imageFiles=sent.Select(r=>r.file).ToArray(),imageSources=sent.Select(r=>r.source).ToArray(),imageNumbers=sent.Select(r=>r.number).ToArray(),referenceContext=context,skills=invoked.Select(s=>s.label).ToArray()};
            referenceContext=context;referenceMappingMismatch=false;
            messages.Add(userMessage);StartActivity(userMessage);activeActivity.clickedMs=clickedMs;Save();Update("Codex 正在思考…");
            var parametersTurn=new Dictionary<string,object>{{"threadId",threadId},{"input",inputs},{"model",string.IsNullOrEmpty(model)?null:model},{"approvalPolicy","never"},{"sandboxPolicy",new{type="readOnly"}}};
            if(effort.Length>0)parametersTurn["effort"]=effort;
            if(Efforts().Length>0)parametersTurn["summary"]="auto";
            activeActivity.preparedMs=NowMs();
            var turn=await rpc.Call("turn/start",parametersTurn);
            var info=CodexRpc.GetObject(turn,"turn");
            // Notifications may complete the turn before the RPC response arrives.
            if(busy && turnId.Length==0 && info!=null)turnId=Json.Str(info,"id");
            if(busy && stopping && turnId.Length>0)await Interrupt();
        }catch(Exception ex){ActivityEntry("failure","error",ex.Message);FinishActivity("failed");busy=false;stopping=false;turnId="";if(draft.Length==0)draft=text;if(rpc==null || !rpc.Running)connected=false;Update(ex.Message);Save();throw;}
    }
    public async Task Stop() {if(!busy)return;stopping=true;ActivityPhase("stopping","正在停止回复");Update("正在停止回复…");if(turnId.Length>0)await Interrupt();}
    async Task Interrupt(){if(interruptSent)return;interruptSent=true;try{await rpc.Call("turn/interrupt",new{threadId=threadId,turnId=turnId});}catch{interruptSent=false;throw;}}
    ChatMessage Assistant(string id) {var message=messages.FirstOrDefault(m=>m.role=="assistant" && m.id==id);if(message!=null)return message;message=new ChatMessage{id=id,role="assistant",text="",images=new string[0]};messages.Add(message);return message;}
    void Notify(string method,Dictionary<string,object> data) {
        if(method=="skills/changed"){skillsStale=true;if(connected && !busy)RefreshSkillsQuietly();return;}
        if(!busy || Json.Str(data,"threadId")!=threadId)return;
        var turn=CodexRpc.GetObject(data,"turn");string eventTurn=Json.Str(data,"turnId",turn==null?"":Json.Str(turn,"id"));
        if(turnId.Length>0 && eventTurn.Length>0 && eventTurn!=turnId)return;
        if(method=="turn/started") {if(activeActivity!=null)activeActivity.acceptedMs=NowMs();turnId=eventTurn;Update(stopping?"正在停止回复…":"Codex 正在思考…");if(stopping)InterruptSafely();}
        else if(method=="item/agentMessage/delta") {Assistant(Json.Str(data,"itemId")).text+=Json.Str(data,"delta");FirstText(Json.Str(data,"delta"));if(!stopping)ActivityPhase("replying","正在回复");Update(stopping?"正在停止回复…":"Codex 正在回复…");}
        else if(method=="item/reasoning/summaryTextDelta") {
            if(!stopping)ActivityPhase("thinking","正在思考");
            ActivityEntry(Json.Str(data,"itemId")+":"+Json.Str(data,"summaryIndex","0"),"summary",Json.Str(data,"delta"),true);Update();
        }
        else if(method=="item/completed") {
            var item=CodexRpc.GetObject(data,"item");if(item!=null && Json.Str(item,"type")=="agentMessage"){Assistant(Json.Str(item,"id")).text=Json.Str(item,"text");FirstText(Json.Str(item,"text"));Save();Update();}
            else if(item!=null && Json.Str(item,"type")=="reasoning"){ActivitySummary(item);Save();Update();}
        }else if(method=="turn/completed") {
            // Completed item text is authoritative even if no delta was emitted.
            if(turn!=null)foreach(var raw in Json.Array(turn,"items")){var item=raw as Dictionary<string,object>;if(item!=null && Json.Str(item,"type")=="agentMessage"){Assistant(Json.Str(item,"id")).text=Json.Str(item,"text");FirstText(Json.Str(item,"text"));}else ActivitySummary(item);}
            busy=false;stopping=false;turnId="";
            string state=turn==null?"failed":Json.Str(turn,"status");var error=CodexRpc.GetObject(turn,"error");
            if(error!=null)ActivityEntry("failure","error",Json.Str(error,"message"));
            FinishActivity(state=="completed"?"completed":state=="interrupted"?"interrupted":"failed");
            Update(state=="completed"?"回复完成":state=="interrupted"?"已停止回复":error==null?"回复失败，请重试。":Json.Str(error,"message","回复失败。"));Save();if(skillsStale && connected)RefreshSkillsQuietly();
        }else if(method=="error"){
            string detail=ReadableRetry(Json.Str(CodexRpc.GetObject(data,"error")??data,"message","Codex 连接暂时出错。"));
            ActivityEntry("error-"+(activeActivity==null?0:activeActivity.entries.Count),"error",detail);
            ActivityPhase(Json.Bool(data,"willRetry")?"reconnecting":"error",detail);Update(detail);
        }
        else if(method=="item/started") {var item=CodexRpc.GetObject(data,"item");if(item!=null && Json.Str(item,"type")=="reasoning"){if(!stopping)ActivityPhase("thinking","正在思考");Update(stopping?"正在停止回复…":"Codex 正在思考…");}}
    }
    async void RefreshSkillsQuietly(){try{await RefreshSkills();}catch{}}
    async void InterruptSafely(){try{await Interrupt();}catch(Exception ex){Update("停止失败："+ex.Message);}}
    public void NewConversation() {
        if(busy)throw new Exception("请先停止当前回复，再开始新对话。");
        ArchiveConversation();conversationId=Guid.NewGuid().ToString("N");draftImages=new object[0];
        threadId="";turnId="";resumed=false;draft="";messages.Clear();previewCache.Clear();referenceContext=new ChatReference[0];referenceMappingMismatch=false;Save();Update(connected?"新对话 · 可以开始聊天":"请连接本机 Codex");
    }
    public async Task Reconnect(string path=null) {if(busy)throw new Exception("请先停止当前回复再重新连接。");if(path!=null)executable=path;connected=false;await Connect();}
    public string Prompt(string messageId,string selectedText) {var message=messages.FirstOrDefault(m=>m.role=="assistant" && m.id==messageId);if(message==null || string.IsNullOrWhiteSpace(message.text))throw new Exception("请先等待回复内容。");
        // A user selection across Markdown emphasis no longer includes its source markers.
        // The local frontend bounds the selection to this reply. Generation requires
        // the separate, explicit Direct Generate button and the fill host checks.
        return ChatGenerationContent.Prompt(message.text,selectedText);}
    public void Dispose(){if(disposed)return;try{Save();}finally{disposed=true;if(rpc!=null)rpc.Dispose();rpc=null;}}
}
}
