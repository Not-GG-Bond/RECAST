using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
// Local UXP transport only. No generation, settings, credentials, paths or
// general Photoshop command endpoint is exposed by this listener.
public sealed class PropertiesBridge:IDisposable {
    public const int DefaultPort=35867;
    public const string ExpectedPanelRuntime="generation-select-20261210";
    public const string NativeCandidateRuntime="native-window-candidate-20261211";
    readonly TcpListener listener;
    readonly Func<string,Dictionary<string,object>,Task<object>> dispatch;
    readonly Func<string> appearance;
    readonly Func<string> theme;
    readonly Func<object> activity;
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly CancellationToken stopped;
    readonly object clientsGate=new object();
    readonly HashSet<TcpClient> clients=new HashSet<TcpClient>();
    int disposed;
    readonly string materialSession=Guid.NewGuid().ToString("N");
    volatile string materialStatus="waiting";
    volatile string materialRuntime="";
    volatile string panelRuntime="";
    volatile string nativeRuntime="";
    int panelContextRequests,panelViewRequests,panelSelectionRequests;
    public int Port {get{return ((IPEndPoint)listener.LocalEndpoint).Port;}}
    public PropertiesBridge(int port,Func<string,Dictionary<string,object>,Task<object>> dispatch,Func<string> appearance=null,Func<object> activity=null,Func<string> theme=null){
        this.dispatch=dispatch;this.appearance=appearance;this.activity=activity;this.theme=theme;stopped=stop.Token;listener=new TcpListener(IPAddress.Loopback,port);listener.Start(8);Accept();
    }
    async void Accept(){while(!stopped.IsCancellationRequested){try{
        var client=await listener.AcceptTcpClientAsync().ConfigureAwait(false);
        lock(clientsGate){if(disposed!=0){Close(client);break;}clients.Add(client);}
        Handle(client);
    }catch(ObjectDisposedException){break;}catch(SocketException){if(stopped.IsCancellationRequested)break;}}}
    static void Close(TcpClient client){try{client.Close();}catch(ObjectDisposedException){}catch(SocketException){}}
    static bool AllowedOrigin(string origin){return origin.Length==0 || origin=="uxp://com.local.recast.properties" || origin=="plugin://com.local.recast.properties" || origin=="file://";}
    async void Handle(TcpClient client){using(client){
        try{
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(stopped))
            using(var readDeadline=timeout.Token.Register(()=>Close(client))){
                // .NET Framework NetworkStream.ReadAsync does not abort an
                // already-pending socket read on token cancellation. Closing
                // the accepted socket enforces the actual I/O deadline.
                timeout.CancelAfter(8000);var stream=client.GetStream();var raw=new MemoryStream();byte[] one=new byte[1];int state=0;
                while(state!=4){int got=await stream.ReadAsync(one,0,1,timeout.Token);if(got==0)return;raw.WriteByte(one[0]);if(raw.Length>8192){await Reply(stream,413,new{ok=false,error="Request too large"},"");return;}state=one[0]==(state%2==0?13:10)?state+1:one[0]==13?1:0;}
                string[] lines=Encoding.ASCII.GetString(raw.ToArray()).Split(new[]{"\r\n"},StringSplitOptions.None),request=lines[0].Split(' ');var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                for(int i=1;i<lines.Length;i++){int colon=lines[i].IndexOf(':');if(colon>0){string key=lines[i].Substring(0,colon).Trim();if(headers.ContainsKey(key)){await Reply(stream,400,new{ok=false,error="Duplicate header"},"");return;}headers[key]=lines[i].Substring(colon+1).Trim();}}
                bool material=request.Length==3 && request[1]=="/v1/material" && request[0]=="POST";
                int limit=material?2*1024*1024:65536,length=0;
                if(headers.ContainsKey("Content-Length") && (!int.TryParse(headers["Content-Length"],out length)||length<0||length>limit)){await Reply(stream,413,new{ok=false,error="Request too large"},"");return;}
                // Consume bounded bodies before returning even a rejected request;
                // closing a socket with unread data can reset it before its reply.
                byte[] body=new byte[length];int offset=0;while(offset<length){int got=await stream.ReadAsync(body,offset,length-offset,timeout.Token);if(got==0)return;offset+=got;}
                // End only the read deadline, before accepting any selection.
                // A slow Photoshop write must keep its original reply and may
                // not become a timed-out write that the panel blindly retries.
                timeout.CancelAfter(Timeout.Infinite);readDeadline.Dispose();timeout.Token.ThrowIfCancellationRequested();
                string origin=headers.ContainsKey("Origin")?headers["Origin"]:"";
                if(request.Length!=3 || !headers.ContainsKey("Host") || (headers["Host"]!="127.0.0.1:"+Port && headers["Host"]!="localhost:"+Port) || !AllowedOrigin(origin)){await Reply(stream,403,new{ok=false,error="Local panel access only"},"");return;}
                if(request[0]=="OPTIONS"){
                    if(origin.Length==0){await Reply(stream,403,new{ok=false},"");return;}
                    await Reply(stream,200,new{ok=true},origin);return;
                }
                if(request[0]=="GET" && request[1]=="/v1/health"){await Reply(stream,200,new{ok=true,product="RECAST",version=BuildInfo.Version,displayVersion=BuildInfo.DisplayVersion,materialSession=materialSession,materialStatus=materialStatus,materialRuntime=materialRuntime,protocol=1,canvasEventsProtocol=1,panelRuntime=panelRuntime,nativeCandidateRuntime=nativeRuntime,nativePropertiesProtocol=1,expectedPanelRuntime=ExpectedPanelRuntime,panelContextRequests=Volatile.Read(ref panelContextRequests),panelViewRequests=Volatile.Read(ref panelViewRequests),panelSelectionRequests=Volatile.Read(ref panelSelectionRequests),uiAppearance=appearance==null?"ios":appearance(),uiTheme=theme==null?"dark":theme(),activity=activity==null?null:activity()},origin);return;}
                if(request[0]!="POST" || (!material && request[1]!="/v1/view" && request[1]!="/v1/select" && request[1]!="/v1/context" && request[1]!="/v1/preview" && request[1]!="/v1/upscale4k" && request[1]!="/v1/reuse")){await Reply(stream,404,new{ok=false,error="Unknown panel operation"},origin);return;}
                if(!headers.ContainsKey("X-RECAST-Panel") || headers["X-RECAST-Panel"]!="1" || !headers.ContainsKey("Content-Type") || !headers["Content-Type"].StartsWith("application/json",StringComparison.OrdinalIgnoreCase) || headers.ContainsKey("Transfer-Encoding") || !headers.ContainsKey("Content-Length") || length<2 || length>(material?limit:16384)){await Reply(stream,400,new{ok=false,error="Invalid panel request"},origin);return;}
                object value=null;string error=null;
                try{
                    var data=Json.Object(Encoding.UTF8.GetString(body));
                    string revision=Json.Str(data,"panelRevision");
                    bool nativeCandidate=revision==NativeCandidateRuntime;
                    // Adobe keeps panel JavaScript alive across package updates.
                    // The previous static-card renderer remains safe to serve;
                    // only the older native-button renderer must be rejected.
                    // Validate this request, not the last diagnostic value.
                    // Material and renderer JavaScript may have different
                    // lifetimes/revisions; neither may impersonate the other.
                    // Rejected or missing revisions leave valid evidence intact.
                    if(!nativeCandidate && revision!=ExpectedPanelRuntime && revision!="paged-cards-0145" && revision!="static-cards-0344")throw new Exception("Photoshop 仍缓存旧属性栏，请保存作品后重启 PS 以启用新版。");
                    if(material)materialRuntime=revision;
                    else if(nativeCandidate)nativeRuntime=revision;
                    else panelRuntime=revision;
                    if(request[1]=="/v1/context")Interlocked.Increment(ref panelContextRequests);
                    if(request[1]=="/v1/view")Interlocked.Increment(ref panelViewRequests);
                    if(request[1]=="/v1/select")Interlocked.Increment(ref panelSelectionRequests);
                    value=await dispatch(request[1],data);
                    if(material)materialStatus=data.ContainsKey("error")?Json.Str(data,"stage")+": "+Json.Str(data,"error"):
                        data.ContainsKey("clear")?"no document":data.ContainsKey("jpeg")?"composite received":"view updated";
                }
                catch(Exception ex){error=ex.Message;}
                await Reply(stream,200,error==null?(object)new{ok=true,value=value}:new{ok=false,error=error},origin);
            }
        }catch(OperationCanceledException){}catch(IOException){}catch(SocketException){}catch(ArgumentException){}catch(InvalidOperationException){}
        finally{lock(clientsGate)clients.Remove(client);}
    }}
    static async Task Reply(NetworkStream stream,int code,object body,string origin){
        byte[] bytes=Encoding.UTF8.GetBytes(Json.Encode(body));
        string cors=origin.Length>0?"Access-Control-Allow-Origin: "+origin+"\r\nVary: Origin\r\nAccess-Control-Allow-Methods: POST, GET, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type, X-RECAST-Panel\r\n":"";
        byte[] head=Encoding.ASCII.GetBytes("HTTP/1.1 "+code+" "+(code==200?"OK":"Error")+"\r\nContent-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\nContent-Length: "+bytes.Length+"\r\nConnection: close\r\n"+cors+"\r\n");
        await stream.WriteAsync(head,0,head.Length);await stream.WriteAsync(bytes,0,bytes.Length);
    }
    public void Dispose(){
        TcpClient[] pending;
        lock(clientsGate){if(disposed!=0)return;disposed=1;pending=new TcpClient[clients.Count];clients.CopyTo(pending);}
        stop.Cancel();listener.Stop();
        foreach(var client in pending)Close(client);
        stop.Dispose();
    }
}
}
