using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PSAICanvas {
// A single, short-lived inbox. No HTTP server, arbitrary paths, active-document
// fallback or unattended insertion. Opening a ticket does not authorize a write.
internal sealed class LinkInbox : IDisposable {
    internal readonly string Ticket=Guid.NewGuid().ToString("N"), ImagePath, Ready, CommitLock;
    internal readonly DateTime Expires=DateTime.UtcNow.AddSeconds(90);
    readonly FileStream ownership;
    FileStream image;
    bool closed, published, cancelled;
    internal bool Live { get {return !closed && !cancelled && DateTime.UtcNow<Expires;} }
    internal bool UnpublishPending { get {return published;} }
    internal bool Cancelled { get {return cancelled;} }
    static string ReadTextShared(string path){
        using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(fs,Encoding.UTF8))
            return reader.ReadToEnd();
    }
    FileStream TryAcquireCommitLock(){
        if(File.Exists(CommitLock))CheckDirectory(CommitLock);
        return new FileStream(CommitLock,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
    internal static string RootForProfile(string localAppData,string profile,bool diagnostic){
        // For isolated DES builds, point the sender's process-local LOCALAPPDATA
        // to this profile's ps-link-local-app-data folder.
        string baseFolder=diagnostic?Path.Combine(profile,"ps-link-local-app-data"):localAppData;
        return Path.Combine(baseFolder,"DesignFlow");
    }
    internal static void CheckDirectory(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("接收目录不能为链接。");
    }
    internal LinkInbox(string root,string route="desktop"){
        if(route!="desktop" && route!="codex" && route!="antigravity")throw new ArgumentException("未知的接收来源。");
        Directory.CreateDirectory(root);CheckDirectory(root);
        string dir=Path.Combine(root,"LinkExchange-v1");Directory.CreateDirectory(dir);CheckDirectory(dir);
        Ready=Path.Combine(dir,"ready.json");ImagePath=Path.Combine(dir,Ticket+".png");CommitLock=Path.Combine(dir,"commit.lock");
        ownership=new FileStream(Path.Combine(dir,"receiver.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        string temp=Path.Combine(dir,Ticket+".json");
        try{
            File.WriteAllText(temp,Json.Encode(new{version=1,ticket=Ticket,route=route,expiresAt=(long)(Expires-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalMilliseconds}),new UTF8Encoding(false));
            using(TryAcquireCommitLock()){
                if(File.Exists(Ready)){
                    CheckDirectory(Ready);
                    // Only the owner of receiver.lock may supersede an abandoned v1 ticket.
                    if(new FileInfo(Ready).Length>1024)throw new IOException("接收清单异常。");
                    Dictionary<string,object> old;
                    try{old=Json.Object(ReadTextShared(Ready));}
                    catch(ArgumentException){throw new IOException("接收清单格式异常。");}
                    catch(InvalidOperationException){throw new IOException("接收清单格式异常。");}
                    Guid prior;
                    if(old==null || Json.Str(old,"version")!="1" || !Guid.TryParseExact(Json.Str(old,"ticket"),"N",out prior))throw new IOException("接收清单版本不兼容。");
                    File.Replace(temp,Ready,null);
                }else File.Move(temp,Ready);
                published=true;
            }
        }catch{Dispose();throw;}finally{try{File.Delete(temp);}catch{}}
    }
    internal void Seal(){
        if(!Live || image!=null)throw new InvalidOperationException("接收已结束，请重新选择目标。");
        CheckDirectory(Path.GetDirectoryName(ImagePath));CheckDirectory(ImagePath);
        image=new FileStream(ImagePath,FileMode.Open,FileAccess.Read,FileShare.Read);
        TryUnpublish();
    }
    internal string Preview(){
        if(image==null || !Live)throw new InvalidOperationException("接收凭据已过期。");
        int w,h;FillCapture.VerifyLocalPng(ImagePath,out w,out h);
        string thumb=VariantPreview.Thumbnail(ImagePath,new Dictionary<string,object>());
        if(String.IsNullOrEmpty(thumb))throw new InvalidDataException("图片预览失败，未插入。");
        return thumb;
    }
    internal bool Matches(string ticket){return Live && image!=null && ticket==Ticket;}
    internal bool TryUnpublish(){
        if(!published)return true;
        try{
            using(TryAcquireCommitLock()){
                if(!File.Exists(Ready)){published=false;return true;}
                if(new FileInfo(Ready).Length>1024){published=false;return false;}
                Dictionary<string,object> manifest;
                try{manifest=Json.Object(ReadTextShared(Ready));}
                catch(ArgumentException){published=false;return false;}
                catch(InvalidOperationException){published=false;return false;}
                if(manifest==null){published=false;return false;}
                if(Json.Str(manifest,"ticket")!=Ticket){published=false;return true;}
                File.Delete(Ready);
                published=false;
                return true;
            }
        }catch(IOException){
            return false;
        }catch(UnauthorizedAccessException){
            return false;
        }
    }
    internal bool TryCancel(){
        cancelled=true;
        bool unpublished=TryUnpublish();
        if(image==null)try{if(File.Exists(ImagePath))File.Delete(ImagePath);}catch{}
        return unpublished;
    }
    public void Dispose(){
        if(closed)return;closed=true;cancelled=true;
        try{TryUnpublish();}
        finally{
            try{if(image!=null)image.Dispose();}catch{}
            try{if(File.Exists(ImagePath))File.Delete(ImagePath);}catch{}
            try{ownership.Dispose();}catch{}
        }
    }
}
public sealed partial class FillBar {
    const int MaxLinkCleanupAttempts=12;
    LinkInbox linkInbox;
    Timer linkTimer;
    string linkSession;
    Dictionary<string,object> linkTarget;
    bool linkPreviewReady,linkApplying;
    int linkCleanupAttempts;
    string LinkExchangeRoot(){
        return LinkInbox.RootForProfile(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                       folder,startupMode.IsDiagnostic);
    }
    string LinkSession(){
        if(!startupMode.AllowPhotoshopReads || closing || preparingUpdate || PropertiesLocked || job!=null || results.Exists(r=>r.Pending) || photoshopPid<=0 || previewIndicator)
            throw new InvalidOperationException("请等待 Photoshop 空闲并结束当前操作。");
        CheckManualSwitch();
        using(var process=LinkPhotoshopConnection.AcquireSingleRunning()){
            if(process.Id!=photoshopPid)throw new InvalidOperationException("无法确定唯一的 Photoshop 实例，未插入。");
            return PhotoshopSession(process);
        }
    }
    async Task<object> ArmLinkReceive(){
        if(linkInbox!=null)throw new InvalidOperationException("请先结束上一次接收。");
        string session=LinkSession();capturingReference=true;UpdateBridgeActivity();
        Dictionary<string,object> target;
        try{target=await Task.Run(()=>FillCapture.ReadInsertTarget(session));}
        finally{capturingReference=false;UpdateBridgeActivity();}
        if(LinkSession()!=session || linkInbox!=null)throw new InvalidOperationException("PS 会话已切换，未启动接收。");
        linkSession=session;linkTarget=target;
        linkInbox=new LinkInbox(LinkExchangeRoot());
        linkTimer=new Timer{Interval=500};linkTimer.Tick+=CheckLinkReceive;linkTimer.Start();
        string scope=Json.Str(target,"boundsSource");
        return new{ticket=linkInbox.Ticket,target=LinkTargetLabel(target)+(scope=="selection"?" · 选区":scope=="artboard"?" · 画板":" · 全图")};
    }
    // Route only one pending image. No API to approve insertion or disclose PS metadata.
    object RouteLinkReceive(string ticket,string route){
        var box=linkInbox;
        if(box==null || !box.Live || linkApplying || linkPreviewReady || !linkTimer.Enabled ||
           ticket!=box.Ticket || File.Exists(box.ImagePath) || (route!="codex" && route!="antigravity"))
            throw new InvalidOperationException("接收状态已变化，未切换来源。");
        // Publish a new ticket, but keep the exact original PS snapshot and session.
        if(!box.TryCancel())throw new IOException("原接收清单正被其他程序读取，尚未撤回，请稍后重试。");
        box.Dispose();
        try{
            linkInbox=new LinkInbox(LinkExchangeRoot(),route);
            return new{ticket=linkInbox.Ticket};
        }catch{EndLinkReceive();throw;}
    }
    async void CheckLinkReceive(object sender,EventArgs args){
        var box=linkInbox;if(box==null || linkApplying)return;
        if(box.Cancelled){
            if(box.TryCancel() || !box.UnpublishPending || ++linkCleanupAttempts>=MaxLinkCleanupAttempts)EndLinkReceive();
            return;
        }
        if(!box.Live){
            if(box.TryCancel() || !box.UnpublishPending || ++linkCleanupAttempts>=MaxLinkCleanupAttempts){
                EndLinkReceive();Post(new{linkEnded=box.Ticket,reason="接收已过期，未插入"});
            }
            return;
        }
        if(linkPreviewReady || !File.Exists(box.ImagePath))return;
        linkTimer.Stop();
        try{
            box.Seal();var preview=await Task.Run(()=>box.Preview());
            if(box!=linkInbox)return;
            if(!box.Live)throw new InvalidOperationException();
            linkPreviewReady=true;linkTimer.Start();Post(new{linkPreview=box.Ticket,thumbnail=preview});
        }catch{if(box==linkInbox){EndLinkReceive();Post(new{linkEnded=box.Ticket,reason="未能验证接收图片，未插入"});}}
    }
    bool CancelLinkReceive(string ticket){
        if(linkApplying || linkInbox==null || linkInbox.Ticket!=ticket)return false;
        if(linkInbox.TryCancel()){EndLinkReceive();return true;}
        if(!linkInbox.UnpublishPending){
            EndLinkReceive();
            throw new IOException("接收清单异常，未删除未知文件。");
        }
        linkCleanupAttempts=0;
        if(linkTimer!=null && !linkTimer.Enabled)linkTimer.Start();
        throw new IOException("接收清单正被其他程序使用，尚未撤回；已停止接收并在释放后自动清理。");
    }
    void EndLinkReceive(){
        if(linkTimer!=null){linkTimer.Stop();linkTimer.Dispose();linkTimer=null;}
        if(linkInbox!=null)linkInbox.Dispose();linkInbox=null;linkTarget=null;linkPreviewReady=false;linkCleanupAttempts=0;
    }
    async Task<object> ApplyLinkReceive(string ticket){
        var box=linkInbox;var target=linkTarget;var session=linkSession;
        if(linkApplying || box==null || !linkPreviewReady || !box.Matches(ticket))throw new InvalidOperationException("本次接收已过期或已处理。");
        linkApplying=true;linkPreviewReady=false;
        try{
            if(LinkSession()!=session)throw new InvalidOperationException("PS 会话已变化，未插入。");
            placing=true;UpdateBridgeActivity();
            try{
                int layer=await Task.Run(()=>FillCapture.InsertImage(target,box.ImagePath,session));
                if(layer<=0)throw new InvalidOperationException("未收到图层编号，请核对 PS，不要重复插入。");
                return new{layerId=layer};
            }finally{placing=false;lastPropertiesContext=null;UpdateBridgeActivity();}
        }finally{linkApplying=false;EndLinkReceive();}
    }
}
}
