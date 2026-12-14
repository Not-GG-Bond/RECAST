using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
// One private stdio connection. Never attach to, terminate, or read credentials
// from the user's running Codex application.
public sealed class CodexRpc : IDisposable {
    readonly object gate=new object();
    readonly Dictionary<string,TaskCompletionSource<Dictionary<string,object>>> pending=new Dictionary<string,TaskCompletionSource<Dictionary<string,object>>>();
    Process process;
    int sequence;
    bool disposed,failed;
    public event Action<string,Dictionary<string,object>> Notification;
    public event Action<string> Disconnected;
    public bool Running { get { lock(gate)return process!=null && !disposed && !failed; } }
    public static string FindExecutable() {
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OpenAI","Codex","bin");
        if(Directory.Exists(root)) {
            var file=Directory.GetDirectories(root).Select(p=>Path.Combine(p,"codex.exe")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            if(file!=null)return file;
        }
        foreach(string dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)) {
            try{string file=Path.Combine(dir.Trim('"'),"codex.exe");if(File.Exists(file))return Path.GetFullPath(file);}catch(ArgumentException){}
        }
        return "";
    }
    public async Task Start(string executable,string cwd,string arguments=null) {
        if(!File.Exists(executable))throw new Exception("未找到 Codex。请先安装并登录 Codex，或在连接设置中选择 codex.exe。");
        lock(gate) {
            if(disposed)throw new ObjectDisposedException("CodexRpc");
            if(process!=null)throw new InvalidOperationException("Codex 已连接。");
            process=new Process {StartInfo=new ProcessStartInfo(executable,arguments??"app-server --listen stdio://") {
                WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            },EnableRaisingEvents=true};
            process.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e){if(e.Data==null)Fail("Codex 连接已断开，请重新连接。");else Receive(e.Data);};
            // Drain diagnostics, but never persist account or protocol payloads.
            process.ErrorDataReceived+=delegate{};
            process.Exited+=delegate{Fail("Codex 进程已退出，请重新连接。");};
            try{process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();}
            catch{process.Dispose();process=null;throw;}
        }
        await Call("initialize",new{clientInfo=new{name="ps_recast",title="Photoshop RECAST",version=BuildInfo.Version}});
        Write(new{method="initialized",@params=new{}});
    }
    public async Task<Dictionary<string,object>> Call(string method,object parameters,int timeoutMilliseconds=60000) {
        string id=Interlocked.Increment(ref sequence).ToString();
        var task=new TaskCompletionSource<Dictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock(gate){if(disposed || failed || process==null)throw new Exception("Codex 尚未连接，请重新连接。");pending.Add(id,task);}
        try {
            Write(new{id=id,method=method,@params=parameters});
            if(await Task.WhenAny(task.Task,Task.Delay(timeoutMilliseconds))!=task.Task) {
                // A timed-out mutating request may still be running. Closing our
                // connection prevents retrying against an unknown active turn.
                Fail("Codex 请求超时，请重新连接后继续。");
                throw new TimeoutException("Codex 请求超时，请重新连接后继续。");
            }
            return await task.Task;
        }finally{lock(gate)pending.Remove(id);}
    }
    void Write(object message) {
        lock(gate){if(disposed || failed || process==null)throw new IOException("Codex 连接已关闭。");byte[] utf8=Encoding.UTF8.GetBytes(Json.Encode(message)+"\n");var input=process.StandardInput.BaseStream;input.Write(utf8,0,utf8.Length);input.Flush();}
    }
    void Receive(string line) {
        Dictionary<string,object> message;
        try{message=Json.Object(line);}catch{Fail("Codex 返回了无效数据，请重新连接。");return;}
        if(message==null)return;
        string method=Json.Str(message,"method");
        object rawId;
        if(message.TryGetValue("id",out rawId) && method.Length==0) {
            TaskCompletionSource<Dictionary<string,object>> task;
            lock(gate){if(!pending.TryGetValue(Convert.ToString(rawId),out task))return;pending.Remove(Convert.ToString(rawId));}
            var error=GetObject(message,"error");
            if(error!=null)task.TrySetException(new Exception(Json.Str(error,"message","Codex 请求失败。")));
            else task.TrySetResult(GetObject(message,"result")??new Dictionary<string,object>());
        }else if(method.Length>0 && message.ContainsKey("id")) {
            // Chat does not approve tools or execute server-initiated actions.
            object result=null;
            if(method.EndsWith("requestApproval"))result=method.Contains("permissions")?(object)new{permissions=new{},scope="turn"}:new{decision="decline"};
            try{if(result!=null)Write(new{id=rawId,result=result});else Write(new{id=rawId,error=new{code=-32601,message="This client supports conversation only."}});}catch(IOException){}
        }else if(method.Length>0) {
            var handler=Notification;if(handler!=null)handler(method,GetObject(message,"params")??new Dictionary<string,object>());
        }
    }
    public static Dictionary<string,object> GetObject(IDictionary<string,object> value,string key) {
        object result;return value!=null && value.TryGetValue(key,out result)?result as Dictionary<string,object>:null;
    }
    void Fail(string error) {
        TaskCompletionSource<Dictionary<string,object>>[] tasks;
        lock(gate){if(disposed || failed)return;failed=true;tasks=pending.Values.ToArray();pending.Clear();}
        foreach(var task in tasks)task.TrySetException(new IOException(error));
        var handler=Disconnected;if(handler!=null)handler(error);
    }
    public void Dispose() {
        Process own;
        TaskCompletionSource<Dictionary<string,object>>[] tasks;
        lock(gate){if(disposed)return;disposed=true;own=process;process=null;tasks=pending.Values.ToArray();pending.Clear();}
        foreach(var task in tasks)task.TrySetException(new ObjectDisposedException("CodexRpc"));
        if(own!=null){try{own.StandardInput.Close();if(!own.WaitForExit(300))own.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}finally{own.Dispose();}}
    }
}
}
