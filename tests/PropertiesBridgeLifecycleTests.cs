using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class PropertiesBridgeLifecycleTests {
    static int failures;
    static void Check(bool value,string label) { Console.WriteLine((value?"PASS: ":"FAIL: ")+label);if(!value)failures++; }
    static TcpClient Open(int port,string request) {
        var client=new TcpClient("127.0.0.1",port);
        byte[] bytes=Encoding.UTF8.GetBytes(request);client.GetStream().Write(bytes,0,bytes.Length);return client;
    }
    static string Request(int port,string path,string body) { return "POST "+path+" HTTP/1.1\r\nHost: 127.0.0.1:"+port+"\r\nContent-Type: application/json\r\nX-AI-Fill-Panel: 1\r\nContent-Length: "+Encoding.UTF8.GetByteCount(body)+"\r\n\r\n"+body; }
    static bool Closed(TcpClient client) { try { return client.Client.Poll(1000,SelectMode.SelectRead) && client.Available==0; } catch(SocketException) { return true; } }
    static async Task<bool> WaitClosed(TcpClient client,int milliseconds) {
        var timer=Stopwatch.StartNew();while(timer.ElapsedMilliseconds<milliseconds){if(Closed(client))return true;await Task.Delay(20);}return Closed(client);
    }
    static async Task<string> ReadReply(TcpClient client) {
        var stream=client.GetStream();var text=new StringBuilder();var buffer=new byte[4096];
        for(;;){var read=stream.ReadAsync(buffer,0,buffer.Length);if(await Task.WhenAny(read,Task.Delay(2500))!=read)throw new Exception("Reply did not finish");int n=await read;if(n==0)return text.ToString();text.Append(Encoding.UTF8.GetString(buffer,0,n));}
    }
    static async Task Run() {
        int dispatched=0;
        using(var bridge=new PropertiesBridge(0,(p,d)=>{Interlocked.Increment(ref dispatched);return Task.FromResult((object)new{matched=true});})) {
            int port=bridge.Port;
            using(var header=Open(port,"POST /v1/view HTTP/1.1\r\nHost: "))
            using(var body=Open(port,"POST /v1/view HTTP/1.1\r\nHost: 127.0.0.1:"+port+"\r\nContent-Length: 50\r\n\r\n{")) {
                bool[] closed=await Task.WhenAll(WaitClosed(header,9500),WaitClosed(body,9500));
                Check(closed[0],"incomplete header socket actually closes at the eight-second read deadline");
                Check(closed[1],"incomplete body socket actually closes at the same bounded deadline");
                Check(dispatched==0,"expired partial requests never dispatch a Photoshop operation");
                using(var health=Open(port,"GET /v1/health HTTP/1.1\r\nHost: 127.0.0.1:"+port+"\r\n\r\n"))Check((await ReadReply(health)).Contains("\"protocol\":1"),"listener still serves a real health request after stale sockets expire");
            }
        }
        var stopping=new PropertiesBridge(0,(p,d)=>Task.FromResult((object)new{}));
        using(var waiting=Open(stopping.Port,"POST /v1/view HTTP/1.1\r\n")) {
            await Task.Delay(100);stopping.Dispose();
            Check(await WaitClosed(waiting,1000),"shutdown closes an already pending network read without waiting for its timeout");
            bool safe=true;try{stopping.Dispose();}catch(ObjectDisposedException){safe=false;}
            Check(safe,"bridge disposal is idempotent");
        }
        var started=new TaskCompletionSource<bool>();var finish=new TaskCompletionSource<object>();int selections=0;
        var accepted=new PropertiesBridge(0,(p,d)=>{Interlocked.Increment(ref selections);started.TrySetResult(true);return finish.Task;});
        string payload="{\"panelRevision\":\""+PropertiesBridge.ExpectedPanelRuntime+"\",\"resultId\":\"fixture\"}";
        using(var selection=Open(accepted.Port,Request(accepted.Port,"/v1/select",payload))) {
            Check(await Task.WhenAny(started.Task,Task.Delay(2000))==started.Task,"complete selection is dispatched exactly once");
            await Task.Delay(8500);
            Check(!Closed(selection),"read timeout does not abandon a selection after it has been accepted");
            finish.TrySetResult(new{selected=true});
            Check((await ReadReply(selection)).Contains("\"selected\":true") && selections==1,"a slow accepted selection returns its original result without retrying the write");
        }
        accepted.Dispose();
        var began=new TaskCompletionSource<bool>();var complete=new TaskCompletionSource<object>();int completed=0;
        var disconnected=new PropertiesBridge(0,async(p,d)=>{began.TrySetResult(true);var value=await complete.Task;Interlocked.Increment(ref completed);return value;});
        using(var selection=Open(disconnected.Port,Request(disconnected.Port,"/v1/select",payload))) {
            await Task.WhenAny(began.Task,Task.Delay(2000));disconnected.Dispose();
            Check(await WaitClosed(selection,1000),"shutdown also releases the socket of an accepted request");
            complete.TrySetResult(new{selected=true});await Task.Delay(100);
            Check(completed==1,"closing transport neither replays nor cancels an accepted host operation");
        }
    }
    static void Main() { try{Run().GetAwaiter().GetResult();}catch(Exception ex){Console.WriteLine("FAIL: "+ex);failures++;}Environment.ExitCode=failures==0?0:1; }
}
