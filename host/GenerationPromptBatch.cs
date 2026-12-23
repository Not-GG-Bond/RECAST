using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
public sealed class GenerationPromptBatch {
    public string[] Prompts {get;private set;}
    public CodexPromptResult Understanding {get;private set;}
    public const string DefaultSelectionInstruction="创成式填充（无提示词）：彻底移除蒙版白色区域内的目标物体、杂物、阴影或瑕疵，并根据选区外四周的真实背景、材质、纹理、透视与光影无缝延展补全；若选区内为空白或透明缺口，则自然延续周围画面补齐。严禁凭空添加无关的新物体或装饰，严禁保留选区原物残影、灰色占位或边缘描边，蒙版黑色区域保持原样。";
    static bool IsImage(string data){return !string.IsNullOrWhiteSpace(data) && data.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase);}
    public static async Task<GenerationPromptBatch> Prepare(CodexPromptPlanner planner,CodexPromptPreferences preferences,string promptMode,string instruction,string reference,ReferenceInput[] references,bool fullImage,bool expanding,int count,StainlessWorkflow workflow,Func<string,Task<string>> legacyRefine,CancellationToken token,bool hasSelectionContext=false,bool hasFullSceneContext=false,string fullSceneContextImage=null,string selectionDetailImage=null,ProductWorkflow productWorkflow=null,bool generativeFill=false){
        // These two skills are direct edits. Do not add a hidden planning call
        // or visual-analysis step to the selected image channel.
        if(productWorkflow!=null)promptMode="direct";
        if(promptMode!="direct" && promptMode!="codex")throw new Exception("请选择直接生图或智能理解模式。");
        token.ThrowIfCancellationRequested();
        bool defaultSelection=generativeFill || (!fullImage && !expanding && string.IsNullOrWhiteSpace(instruction));
        if(defaultSelection && string.IsNullOrWhiteSpace(instruction))instruction=DefaultSelectionInstruction;
        string scope=fullImage?"本次编辑整张画面。":expanding?"本次是扩图，仅补全空白及衔接区域，保持已有画面主体与构图。":"仅修改蒙版指定的选区内容，保持选区外画面不变。";
        if(defaultSelection)scope+="这是无提示词的 Photoshop 创成式填充：将选区内视为需要消除并自然补全的区域，依据四周背景与纹理无缝重建干净连贯的画面，禁止凭空新增无关物体。";
        string prompt=fullImage?"本次未建立选区，编辑范围为整张底图。按以下要求调整整张画面，保持用户未要求改变的内容："+instruction:instruction;
        CodexPromptResult understanding=null;
        if(promptMode=="codex"){
            if(workflow!=null)scope+="当前已选不锈钢优化技能；仅将用户补充要求转为明确的视觉要求，固定四种材质方案由插件分别处理，不自行增加或选择方案。";
            bool includeFullScene=hasFullSceneContext && IsImage(fullSceneContextImage);
            bool includeSelectionDetail=hasSelectionContext && IsImage(selectionDetailImage);
            int fullSceneImage=includeFullScene?references.Length+2:0;
            int detailImage=includeSelectionDetail?references.Length+(includeFullScene?3:2):0;
            string plannerInstruction=ReferenceInput.Guide(scope+"\n用户要求："+instruction,references,fullImage);
            if(fullSceneImage>0 || detailImage>0)plannerInstruction=SelectionContext.AppendInstruction(plannerInstruction,fullSceneImage,detailImage);
            var plannerImages=new System.Collections.Generic.List<string>{reference};plannerImages.AddRange(references.Select(r=>r.DataUrl));
            var imageDescriptions=new System.Collections.Generic.List<string>{"图片1：本次 Photoshop 当前画面，是唯一输出画幅与坐标基准。"};
            for(int i=0;i<references.Length;i++){
                int mention=references[i].MentionId>0?references[i].MentionId:i+1;
                imageDescriptions.Add("图片"+(i+2)+"：用户提供的参考图"+mention+"，只按用户要求参考其中的内容。\n");
            }
            if(includeFullScene){plannerImages.Add(fullSceneContextImage);imageDescriptions.Add("图片"+fullSceneImage+"：当前 Photoshop 整张画面的场景定位图，用来判断选区对象身份、位置和周围关系；不是输出画幅，也不是用户参考图。\n");}
            if(includeSelectionDetail){plannerImages.Add(selectionDetailImage);imageDescriptions.Add("图片"+detailImage+"：从当前画面选区附近截取的原始细节图，用于辨认纹理和邻接内容；不是输出画幅，也不是用户参考图。\n");}
            understanding=await planner.Plan(plannerInstruction,plannerImages.ToArray(),preferences,token,references.Select((r,i)=>r.MentionId>0?r.MentionId:i+1).ToArray(),fullSceneImage>0 || detailImage>0?imageDescriptions.ToArray():null);
            prompt=understanding.Prompt;
        }else if(legacyRefine!=null && productWorkflow==null)prompt=await legacyRefine(ReferenceInput.Guide(fullImage?prompt:"仅修改蒙版指定的选区内容："+instruction,references,fullImage));
        token.ThrowIfCancellationRequested();
        prompt=ReferenceInput.Guide(prompt,references,fullImage);
        prompt=(fullImage?"编辑范围为整张底图。":expanding?"只补全扩图空白与衔接区域，保留已有主体。":defaultSelection?"Photoshop 创成式填充（无提示词）：移除蒙版白色区域内的杂物/占位并按四周背景材质、纹理、透视与光影无缝补齐，禁止凭空添加新物体，选区外保持不变。":"仅修改蒙版选区内，选区外保持不变。")+"\n"+prompt;
        if(expanding)prompt=OutpaintContext.AppendInstruction(prompt+"\n"+OutpaintContext.AnchorInstruction(references.Length),"",references.Length+2);
        var prompts=Enumerable.Range(1,count).Select(index=>{
            string result=workflow!=null?ReferenceInput.Guide(workflow.Prompt(index,fullImage)+(understanding==null?"":"\n结合底图理解后的用户补充要求（仍遵守上述技能边界与本张方案）：\n"+understanding.Prompt),references,fullImage):prompt;
            if(productWorkflow!=null)result=ReferenceInput.Guide(productWorkflow.Prompt(index,fullImage),references,fullImage);
            if(fullImage || expanding)return result;
            int fullSceneImage=hasFullSceneContext?references.Length+2:0;
            int detailImage=hasSelectionContext?references.Length+(hasFullSceneContext?3:2):0;
            return fullSceneImage>0 || detailImage>0?SelectionContext.AppendInstruction(result,fullSceneImage,detailImage):result;
        }).ToArray();
        return new GenerationPromptBatch{Prompts=prompts,Understanding=understanding};
    }
}
}
