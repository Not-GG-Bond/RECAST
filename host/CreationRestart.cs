using System;

namespace PSAICanvas {
// Called only when a window first loads a project from disk. Metadata reads and
// cached projects must never interrupt a live operation.
internal static class CreationRestart {
    public static bool Normalize(CreationProject project){
        bool changed=false;
        foreach(var scene in project.scenes)foreach(var request in scene.requests??new System.Collections.Generic.List<CreationRequest>()){
            string phase=null,message=null;
            switch(request.phase){
                case "generation-submitted":
                    phase="generation-unknown";message="上次退出时提交结果未确认。请查询原任务；不会重新提交或再次扣费。";break;
                case "generation-planning":
                    phase="failed-planning";message="上次退出发生在生图提交前。可恢复原快照中的方案；恢复方案不会生图，确认配置后再点击生成。";break;
                case "discussion-retrying":
                    phase="failed-discussion";message="上次讨论被中断。可使用原快照重试讨论，不提交生图。";break;
                case "accepted":
                    phase="failed-before-submit";message="上次请求在提交生图前中断。可恢复原文字到草稿，核对当前画面、参考与配置后再发送。";break;
            }
            if(phase==null)continue;
            request.phase=phase;request.error=message+(string.IsNullOrEmpty(request.error)?"":"\n原记录："+request.error);
            request.updatedAt=DateTime.UtcNow.ToString("o");changed=true;
        }
        return changed;
    }
}
}
