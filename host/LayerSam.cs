using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
namespace PSAICanvas {
public sealed partial class FillBar {
    sealed partial class LayerStudioPage {
        sealed class LocalSam {
            readonly Process worker;
            public LocalSam(string dir,bool assist=false){
                var script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"hover_sam.py");
                var start=new ProcessStartInfo(Path.Combine(dir,@"env\Scripts\python.exe"),"-I -u \""+script+"\" \""+dir+"\""+(assist?" --assist":"")){
                    WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
                worker=Process.Start(start);
            }
            public async Task<string> Query(string line,int timeoutMs){
                var reply=Task.Run(delegate{
                    lock(worker){worker.StandardInput.WriteLine(line);worker.StandardInput.Flush();}
                    var answer=worker.StandardOutput.ReadLine();if(answer==null)throw new IOException();return answer;
                });
                using(var timeout=new System.Threading.CancellationTokenSource()){
                    if(await Task.WhenAny(reply,Task.Delay(timeoutMs,timeout.Token)).ConfigureAwait(false)!=reply)throw new TimeoutException();
                    timeout.Cancel();return await reply.ConfigureAwait(false);
                }
            }
            public void Close(){lock(worker){try{worker.StandardInput.Close();}catch(IOException){}finally{worker.Dispose();}}}
        }
        LocalSam sam;
        int serial,rank,candidate;
        Point aim=new Point(-1,-1);
        bool busy,ready,pending,clickWaiting,clickAdd;
        void CancelAim(){serial++;pending=clickWaiting=false;aim=new Point(-1,-1);rank=0;boxPrompt=null;draggingBox=false;}
        void StopSam(){
            StopAssist();CancelAim();var old=sam;sam=null;ready=busy=false;
            if(old!=null)Task.Run(()=>old.Close());
        }
        static string ResolveSamDirectory(string userDir){
            string bundled=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sam-v1");
            if(File.Exists(Path.Combine(bundled,@"env\Scripts\python.exe")))return bundled;
            return userDir;
        }
        async void StartSam(){
            var current=map;
            LocalSam client=null;
            try{
                client=sam=new LocalSam(ResolveSamDirectory(host.FilePath("sam-v1")));
                string url=Json.Str(snapshot,"image");
                var result=await Task.Run(()=>client.Query("I "+url.Substring(url.IndexOf(',')+1),60000));
                if(current!=map || client!=sam || IsDisposed)return;
                if(result!="ready "+current.w+" "+current.h)throw new IOException();ready=true;
                if(!running)info.Text="点选物体开始编辑";
                if(!pending && Visible)Aim(canvas.PointToClient(System.Windows.Forms.Cursor.Position),false);Pump();
            }catch{if(current==map && client==sam && !IsDisposed){StopSam();if(!running)info.Text="本地分割启动失败，请检查模型安装后重新获取画面。";}}
        }
        void Aim(Point pt,bool cycle,bool detail=false,bool click=false,bool add=false){
            var r=View();if(sam==null || moving || running || brushing || stale || sampleColor || draggingBox || editResult!=null)return;
            if(clickWaiting && !click)return;
            if(!r.Contains(pt)){CancelAim();Highlight(0);return;}
            bool same=Math.Abs(pt.X-aim.X)<3 && Math.Abs(pt.Y-aim.Y)<3;
            if(!click && !cycle && same && (pending || busy || At(pt)==hot && hot!=0))return;
            if(!click && !cycle && hot!=0 && At(pt)==hot && rank==0 && !pending){aim=pt;return;}
            rank=detail?3:cycle?(same && rank<3?(rank+1)%3:0):click && same?rank:0;
            aim=pt;serial++;clickWaiting=click;clickAdd=add;
            int id=At(pt);
            if(picked.Contains(id)){pending=clickWaiting=false;Highlight(0);return;}
            if(detail)info.Text="正在识别鼠标附近的细节…";
            if(id!=hot || cycle)Highlight(0);
            pending=true;Pump();
        }
        async void Pump(){
            if(!ready || busy || !pending || running)return;
            var client=sam;busy=true;
            try{
                while(client==sam && pending && !running){
                    // Coalesce motion without waiting for the pointer to stop.
                    if(!clickWaiting)await Task.Delay(12);
                    if(client!=sam || !pending || running)continue;
                    int stamp=serial;pending=false;var origin=aim;int requestedRank=rank;
                    var r=View();if(!r.Contains(aim)){CancelAim();continue;}
                    string query=String.Format(System.Globalization.CultureInfo.InvariantCulture,"{0} {1} {2}",(aim.X-r.X)/(double)r.Width,(aim.Y-r.Y)/(double)r.Height,rank);
                    var box=boxPrompt;boxPrompt=null;
                    if(box!=null)query+=box;
                    var bytes=Convert.FromBase64String(await client.Query(query,requestedRank==3?30000:10000));
                    if(client!=sam || running || IsDisposed)continue;
                    if(stamp!=serial && (!pending || clickWaiting || requestedRank!=rank || Math.Abs(origin.X-aim.X)>10 || Math.Abs(origin.Y-aim.Y)>10))continue;
                    map.Candidate(bytes,picked,++candidate);
                    bool hit=box==null?At(aim)==candidate:map.HasLabel(candidate);
                    // Allow a narrow hollow stroke to be targeted without adding
                    // any pointer pixels to the actual extraction mask.
                    if(!hit && box==null && requestedRank==0 && At(aim)==0){
                        int x=(aim.X-r.X)*map.w/r.Width,y=(aim.Y-r.Y)*map.h/r.Height;
                        if(map.Near(x,y,candidate)){
                            var bounds=map.BoundsOf(new System.Collections.Generic.HashSet<int>{candidate});
                            hit=Math.Max(bounds.Width,bounds.Height)<110 && Math.Min(bounds.Width,bounds.Height)>15;
                        }
                    }
                    if(!hit){
                        if(clickWaiting || requestedRank==3)info.Text="未命中目标，试试在物体内部右键切换轮廓";
                        clickWaiting=false;Highlight(0,true);continue;
                    }
                    if(clickWaiting){Pick(candidate,clickAdd);continue;}
                    Highlight(candidate,true);LabelHover(candidate,bytes);
                    if(requestedRank==3)info.Text="局部精细预选 · 单击确认 · Shift 追加";
                    else if(requestedRank!=0)info.Text="候选轮廓 "+(rank+1)+" / 3 · 右键切换";
                    else if(!stale && picked.Count==0 && !sheetOpen)info.Text="单击选取 · 拖动框选";
                }
            }catch{if(client==sam && !IsDisposed){StopSam();info.Text="本地识别中断，请重新获取画面。";}}
            finally{if(client==sam)busy=false;}
        }
    }
}
}
