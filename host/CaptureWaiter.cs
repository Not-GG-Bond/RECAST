using System;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
public enum CaptureAccess { Ready, OtherApp, DifferentDocument, Dialog, InputHeld }
public static class CaptureWaiter {
    public static async Task<T> Capture<T>(Func<T> capture,Func<CaptureAccess> access,Action<string> waiting,CancellationToken token,int retryMilliseconds=900,Func<bool> commitCrop=null) {
        bool committed=false;
        while(true) {
            token.ThrowIfCancellationRequested();
            var state=access();
            if(state==CaptureAccess.Ready) {
                try{return capture();}
                // Retry only rejected calls that did not execute a Photoshop script.
                // Capture failures after a script starts are surfaced without retry.
                catch(PhotoshopBusyException) {
                    token.ThrowIfCancellationRequested();
                    if(!committed && commitCrop!=null && access()==CaptureAccess.Ready && commitCrop()) {
                        committed=true;waiting("正在确认当前裁剪，随后自动读取新画布…");
                    } else waiting(committed?"正在等待 PS 完成裁剪…":"PS 正在操作中；裁剪将自动确认，其他变换或对话框请先完成");
                }
            } else if(state==CaptureAccess.DifferentDocument)waiting("请切回点击生成时的原文档，完成裁剪后自动继续");
            else if(state==CaptureAccess.Dialog)waiting("请先完成或关闭 PS 中的对话框，随后会自动继续生成");
            else if(state==CaptureAccess.InputHeld)waiting("等待你结束当前拖动或按键操作，随后自动读取画面");
            else waiting("任务已保留 · 切回 PS 并完成裁剪后自动继续生成");
            await Task.Delay(retryMilliseconds,token);
        }
    }
}
}
