using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace PSAICanvas {
// Recovery and precisely scoped cancellation through the official native MCP.
// The native CLI 0.7.24 cannot inspect a headless node, even though it can submit it.
internal sealed class DesignFlowMcp : IDisposable {
    readonly Process process;
    int sequence;
    internal static Func<string,Dictionary<string,object>,CancellationToken,Dictionary<string,object>> Reader;
    internal DesignFlowMcp(string cli,CancellationToken cancellation=default(CancellationToken)) {
        cancellation.ThrowIfCancellationRequested();
        if(Reader!=null)return;
        string executable=Path.Combine(Path.GetDirectoryName(DesignFlow.Locate(cli)),"designflow-desktop.exe");
        if(!File.Exists(executable))throw new Exception("DesignFlow 官方后台恢复组件缺失；请保留原任务，不要重新生成。");
        var start=new ProcessStartInfo{FileName=executable,Arguments="--mcp-stdio --kind ai-fill",UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        process=Process.Start(start);
        process.StandardInput.AutoFlush=true;
        process.ErrorDataReceived+=(s,e)=>{};process.BeginErrorReadLine();
        try{
            Call("initialize",new{protocolVersion="2024-11-05",capabilities=new{},clientInfo=new{name="RECAST",version=BuildInfo.Version}},cancellation);
            process.StandardInput.WriteLine(Json.Encode(new{jsonrpc="2.0",method="notifications/initialized"}));
        }catch{Dispose();throw;}
    }
    Dictionary<string,object> Call(string method,object arguments,CancellationToken token) {
        int id=++sequence;
        process.StandardInput.WriteLine(Json.Encode(new{jsonrpc="2.0",id=id,method=method,@params=arguments}));
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<45000){
            var read=process.StandardOutput.ReadLineAsync();
            while(!read.Wait(100)){token.ThrowIfCancellationRequested();if(clock.ElapsedMilliseconds>=45000)throw new Exception("DesignFlow 后台查询超时；原任务保留，未重新提交。");}
            string line=read.GetAwaiter().GetResult();if(line==null)throw new Exception("DesignFlow 后台查询连接中断；原任务保留，未重新提交。");
            var message=Json.Object(line);if(Json.Str(message,"id")!=id.ToString())continue;
            if(message.ContainsKey("error"))throw new Exception("DesignFlow 官方后台查询未完成；原任务保留，未重新提交。");
            return DesignFlow.Object(message,"result");
        }
        throw new Exception("DesignFlow 后台查询超时；原任务保留，未重新提交。");
    }
    internal Dictionary<string,object> ReadJob(string jobId,CancellationToken token,bool wait=false) {
        token.ThrowIfCancellationRequested();
        var arguments=new Dictionary<string,object>{{"jobId",jobId},{"wait",wait}};
        if(wait)arguments["timeoutMs"]=15000; // below the 45s stdio deadline; stop requests never wait
        if(Reader!=null)return Reader("designflow_query_request",arguments,token);
        var response=Call("tools/call",new{name="designflow_query_request",arguments=arguments},token);
        var block=Json.Array(response,"content").OfType<Dictionary<string,object>>().FirstOrDefault(c=>Json.Str(c,"type")=="text");
        if(block==null)throw new Exception("DesignFlow 后台任务返回无效；未重新提交。");
        var result=Json.Object(Json.Str(block,"text"));
        if(Json.Bool(response,"isError") || result.ContainsKey("ok")&&!Json.Bool(result,"ok"))throw new Exception("DesignFlow 无法读取原后台任务；请保留任务编号，未重新提交。");
        return result;
    }
    internal void Stop(string canvasId,string executionId,string[] nodeIds,CancellationToken token){
        var arguments=new Dictionary<string,object>{{"canvasId",canvasId},{"reason","RECAST 用户停止本次生成"}};
        if(!String.IsNullOrEmpty(executionId))arguments["executionId"]=executionId;
        else if(nodeIds!=null && nodeIds.Length>0)arguments["nodeIds"]=nodeIds;
        else throw new InvalidOperationException("缺少精确的远端停止目标。");
        var response=Reader!=null?Reader("designflow_stop_execution",arguments,token):Call("tools/call",new{name="designflow_stop_execution",arguments=arguments},token);
        if(Json.Bool(response,"isError") || response.ContainsKey("ok")&&!Json.Bool(response,"ok"))throw new Exception("DesignFlow 未确认停止请求；仍可恢复原任务。");
        var block=Json.Array(response,"content").OfType<Dictionary<string,object>>().FirstOrDefault(c=>Json.Str(c,"type")=="text");
        if(block!=null){var result=Json.Object(Json.Str(block,"text"));if(result.ContainsKey("ok")&&!Json.Bool(result,"ok"))throw new Exception("DesignFlow 未确认停止请求；仍可恢复原任务。");}
    }
    public void Dispose(){if(process==null)return;try{process.StandardInput.Close();if(!process.WaitForExit(1000))process.Kill();}catch(InvalidOperationException){}finally{process.Dispose();}}
}
}
