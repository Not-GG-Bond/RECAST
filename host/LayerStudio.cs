using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PSAICanvas {
public sealed partial class FillBar {
    LayerStudioPage layerStudio;
    bool studioOpen;
    void FitStudio(){
        var area=layerStudio.Viewport;
        if(area.IsEmpty){
            var client=PhotoshopPanelHost.ClientScreenBounds(photoshop);
            int width=Math.Min(client.Width,540*DeviceDpi/96);
            area=new Rectangle(client.Left+(client.Width-width)/2,client.Top+110*DeviceDpi/96,width,66*DeviceDpi/96);
        }
        var box=new Rectangle(embedded?PhotoshopPanelHost.ClientPosition(photoshop,area.Left,area.Top):area.Location,area.Size);
        if((embedded?TaskbarBoundsCommit.ChildBounds(this):Bounds)!=box){TaskbarBoundsCommit.Set(this,box);ApplyAppearance();TaskbarBoundsCommit.Invalidate(this);}
    }
    void ReturnToBar(){
        if(!studioOpen)return;
        layerStudio.LeavePage();
        studioOpen=false;layerStudio.Hide();
        // A late rest-ready acknowledgement must not re-clip the restored WebView.
        pendingResting=null;taskbarResting=false;taskbarRestPolicy.Reset();
        ResizeTaskbar();web.Show();web.BringToFront();ApplyAppearance();
        PostMaterialOrigin();Post(new{taskbarResting=false,taskbarRestCommitted=restTransitionSerial});
        TaskbarBoundsCommit.Invalidate(web);TaskbarBoundsCommit.Invalidate(this);
        focusGuard.ReleaseTo(photoshop);focusGuard.RefreshFocus();SurfaceTrace("studio-return");
    }
    void OpenLayerStudio() {
        if(!startupMode.AllowPhotoshopReads)throw new Exception("当前模式不能读取 Photoshop。");
        if(studioOpen)return;
        if(layerStudio==null || layerStudio.IsDisposed){layerStudio=new LayerStudioPage(this){Dock=DockStyle.Fill,Visible=false};Controls.Add(layerStudio);}
        taskbarClose.Hide();taskbarOpacity.SetActive(true);web.Hide();studioOpen=true;
        try{MinimumSize=Size.Empty;layerStudio.StartDirect();FitStudio();ApplyAppearance();layerStudio.Show();layerStudio.BringToFront();layerStudio.EnterPage();}
        catch{ReturnToBar();throw;}
    }
    sealed partial class LayerStudioPage : UserControl {
        readonly FillBar host;
        readonly StudioPicture canvas=new StudioPicture {Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.FromArgb(26,26,28)};
        readonly Label info=new Label {Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,Padding=new Padding(14,0,14,0),ForeColor=Color.FromArgb(168,175,186)};
        readonly TextBox prompt=new TextBox {Multiline=true,Height=80,BorderStyle=BorderStyle.FixedSingle,BackColor=Color.FromArgb(21,23,27),ForeColor=Color.White};
        readonly CheckedListBox layers=new CheckedListBox {CheckOnClick=true,Height=160,BorderStyle=BorderStyle.None,BackColor=Color.FromArgb(32,35,41),ForeColor=Color.White};
        Button get,run,apply,compare,back,cloudTab;
        Label resultTitle,cloudTitle,chargeNote;
        bool sheetOpen;
        public int FrameWidth(int available,int h){
            if(source==null)return Math.Min(available,Px(436));
            return Math.Min(available,Math.Max(Px(436),(int)((h-Px(48))*(double)source.Width/source.Height)+Px(28)));
        }
        readonly System.Windows.Forms.Timer elapsed=new System.Windows.Forms.Timer{Interval=1000};
        readonly System.Windows.Forms.Timer idleRelease=new System.Windows.Forms.Timer{Interval=120000};
        readonly ToolTip tip=new ToolTip{AutoPopDelay=12000};
        Bitmap[] previews=new Bitmap[0];
        bool stale,validating,renderQueued;
        Map snapshot;
        Bitmap source,composite;
        string[] files=new string[0];
        bool running,updating;
        CancellationTokenSource ownJob;
        public LayerStudioPage(FillBar owner){
            host=owner;Text=AccessibleName="智能分层";
            Font=new Font("Microsoft YaHei UI",10);BackColor=Color.FromArgb(23,25,29);ForeColor=Color.White;
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(980,660);

            BackColor=canvas.BackColor=Color.FromArgb(22,22,24);
            BuildCanvas();canvas.Invalidated+=delegate{dirty=true;};
            info.TextChanged+=delegate{tip.SetToolTip(info,info.Text+"\nShift 追加 · 右键切换轮廓 · Alt + 右键精细识别\nCtrl 拖动补选 · Alt 拖动擦除 · Ctrl + Z 撤销 · Esc 返回");};
            elapsed.Tick+=delegate{if(running && !validating)info.Text=(ownJob.IsCancellationRequested?"正在停止":detecting?"识别画面物体":editing?"编辑物体":"等待云端分层")+" · "+(int)host.jobClock.Elapsed.TotalSeconds+" 秒";};
            layers.ItemCheck+=delegate {if(!updating && !renderQueued){renderQueued=true;BeginInvoke((Action)delegate{renderQueued=false;Render();});}};
            idleRelease.Tick+=delegate{ReleaseIdleModel();};
            BindHover();Sync();
        }
        public void LeavePage(){
            StopDirect();
            grip=null;EndBrush();CancelAim();Highlight(0);
            idleRelease.Stop();if(files.Length==0)idleRelease.Start();
        }
        void ReleaseIdleModel(){
            if(running)return;
            idleRelease.Stop();
            if(host.studioOpen || files.Length!=0)return;
            if(picked.Count>0 || objects.Count>0 || HasDraft){StopSam();return;}
            ClearHover();canvas.Image=null;snapshot=null;
            if(source!=null){source.Dispose();source=null;}
            Sync();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==Keys.Escape)escapeDown=true;
            if(moving){
                if(key==Keys.Escape){CancelMove();Sync();info.Text="已取消 · 保留原选区";}
                else if(key==Keys.Enter)ConfirmMove();
                return true;
            }
            if(key==Keys.Escape && sampleColor){sampleColor=false;canvas.Cursor=Cursors.Default;canvas.Invalidate();info.Text="已取消取色";return true;}
            if(key==Keys.Escape && running){host.ReturnToBar();return true;}
            if(key==Keys.Escape && !running){
                if(sheetOpen){sheetOpen=false;Sync();}
                else if(editResult!=null){DropPreview();Sync();}
                else if(tool!=Tool.None){SetTool(Tool.None);}
                else if(files.Length==0 && picked.Count>0)ClearSelection();
                else host.ReturnToBar();
                return true;
            }
            if(instruction.Focused || hex.Focused || prompt.Focused || running || editResult!=null)return base.ProcessCmdKey(ref msg,key);
            if(key==(Keys.Control|Keys.Z) && files.Length==0){if(undoLabels!=null)UndoSelection();else UndoEdit();return true;}
            if(key==Keys.Delete && !brushing && picked.Count>0){ClearSelection();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        public void EnterPage(){
            idleRelease.Stop();
            if(running)return;
            if(snapshot!=null){
                try{Ready();VerifyTarget();if(files.Length>0 || sam!=null){Sync();return;}
                    if(HasDraft || picked.Count>0 || objects.Count>0){info.Text="已保留选区 · 正在恢复本地识别…";StartSam();Sync();return;}}
                catch(Exception){if(HasDraft || files.Length!=0 || picked.Count>0){info.Text="已暂停，编辑已保留 · 请恢复原画面或刷新";Sync();return;}}
            }
            CaptureSource(this,EventArgs.Empty);
        }
        // Import creates new Photoshop history states. Only retire the snapshot
        // after a successful write. Reopening will capture the current document,
        // while failed writes and unfinished edits retain their original target.
        void FinishImport(string message){
            stale=true;snapshot=null;
            if(canvas.Direct)SuspendInk(null);
            sheetOpen=false;ClearDraft();ClearHover();ReleasePreviews();
            files=new string[0];layers.Items.Clear();canvas.Image=null;
            if(composite!=null){composite.Dispose();composite=null;}
            if(source!=null){source.Dispose();source=null;}
            info.Text=message;
            if(host.studioOpen){host.ReturnToBar();host.Status(message,"complete");}
        }
        void VerifyTarget(){
            stale=true;FillCapture.VerifyStudioTarget((Map)snapshot["meta"]);stale=false;
        }
        void Ready(){if(host.job!=null || host.placing || host.capturingReference || host.closing || host.results.Any(r=>r.Pending))throw new Exception("请先完成主栏任务或载入待处理结果。");}
        void Sync(){
            if(canvas.Direct && stale)SuspendInk(null);
            get.Enabled=prompt.Enabled=layers.Enabled=!running && !moving;
            if(HasDraft && !stale)get.Enabled=false;
            if(stale && !running)get.Enabled=true;
            bool hasLayers=files.Length>0;
            cloudTab.Enabled=!moving && !running && editResult==null && (!stale || hasLayers) && source!=null;
            cloudTab.Text=sheetOpen?"收起分层":hasLayers?"结果图层":"整图分层";
            cloudTitle.Visible=chargeNote.Visible=prompt.Visible=run.Visible=!hasLayers && !running;
            resultTitle.Visible=layers.Visible=compare.Visible=apply.Visible=hasLayers;
            layerSheet.Visible=sheetOpen && !running;
            stop.Visible=running;stop.Enabled=running && ownJob!=null && !ownJob.IsCancellationRequested;
            stop.Text=stop.Enabled?"取消任务":"正在停止";
            run.Enabled=source!=null && !running && !stale;
            SyncObjects(!hasLayers);
            compare.Enabled=composite!=null;apply.Enabled=!stale && !running && composite!=null && layers.CheckedItems.Count>0;
            apply.Text="回填到 PS  ·  "+layers.CheckedItems.Count+" 层";
        }
        void CaptureSource(object sender,EventArgs e){
            try{
                if(HasDraft && MessageBox.Show(this,"刷新会放弃还没回填的编辑，继续吗？",Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
                if(canvas.Direct){SuspendInk(null);checkAfter=DateTime.MinValue;}
                Ready();host.capturingReference=true;host.UpdateBridgeActivity();
                Map next;
                try{next=FillCapture.CaptureStudio(host.FilePath("temp"));}finally{host.capturingReference=false;host.UpdateBridgeActivity();}
                string url=Json.Str(next,"image");
                using(var stream=new MemoryStream(Convert.FromBase64String(url.Substring(url.IndexOf(',')+1))))
                using(var image=Image.FromStream(stream)){
                    var fresh=new Bitmap(image);canvas.Image=null;if(source!=null)source.Dispose();source=fresh;
                }
                sheetOpen=false;
                if(host.studioOpen)host.FitStudio();
                ClearDraft();stale=false;snapshot=next;info.Text=Json.Str((Map)next["meta"],"docName")+"   ·   正在本地分析物体…";SetFiles(null);
            }catch(Exception ex){stale=true;info.Text=ex.Message;Sync();}
        }
        void ReleasePreviews(){foreach(var p in previews)if(p!=null)p.Dispose();previews=new Bitmap[0];}
        // Stage a complete result before replacing the user's existing selection.
        sealed class LayerPreview : IDisposable {
            public readonly HoverMap HitMap;
            public readonly string[] Files;
            public readonly System.Collections.Generic.List<Bitmap> Images=new System.Collections.Generic.List<Bitmap>();
            public LayerPreview(string dir,Size document,Size sourceSize,CancellationToken token){
                HitMap=new HoverMap(sourceSize);
                double ratio=Math.Min(1,1600.0/Math.Max(sourceSize.Width,sourceSize.Height));
                var size=new Size(Math.Max(1,(int)(sourceSize.Width*ratio)),Math.Max(1,(int)(sourceSize.Height*ratio)));
                try{
                    Files=ApiClient.CheckLayers(dir,document.Width,document.Height,delegate(Bitmap image){
                        if(Images.Count>0)HitMap.AddForeground(image,Images.Count);
                        Images.Add(new Bitmap(image,size));
                    },token);
                }catch{Dispose();throw;}
            }
            public void Dispose(){foreach(var image in Images)image.Dispose();Images.Clear();}
        }
        void SetFiles(LayerPreview result){
            ClearHover();ReleasePreviews();
            if(result==null){files=new string[0];map=new HoverMap(source.Size);StartSam();}
            else{sheetOpen=true;files=result.Files;map=result.HitMap;previews=result.Images.ToArray();result.Images.Clear();}
            updating=true;layers.Items.Clear();
            for(int i=files.Length-1;i>=0;i--)layers.Items.Add(i==0?"补全背景":"前景 "+i,true);
            updating=false;Render();
        }
        void ShowImage(bool original){canvas.Image=original?source:composite;compare.Text=original?"查看合成":"查看原图";}
        void Render(){
            if(IsDisposed)return;
            var old=composite;composite=null;
            try{
                if(files.Length>0){
                    composite=new Bitmap(previews[0].Width,previews[0].Height);
                    using(var g=Graphics.FromImage(composite))for(int i=0;i<files.Length;i++)if(layers.GetItemChecked(files.Length-1-i))
                    {
                        g.DrawImageUnscaled(previews[i],0,0);
                    }
                }
            }catch(Exception ex){info.Text=ex.Message;if(composite!=null)composite.Dispose();composite=null;}
            ShowImage(composite==null);if(old!=null)old.Dispose();Sync();
        }
        async void Generate(object sender,EventArgs e){
            if(running){if(ownJob!=null)ownJob.Cancel();Sync();info.Text="正在停止 · 已提交的请求可能计费";return;}
            try{
                Ready();var cfg=new Map(host.settings);var key=host.apiKey;
                if(!host.startupMode.AllowPaidRequests || Json.Str(cfg,"generationChannel","api")!="api" || Json.Str(cfg,"imageModel")!=ModelCatalog.Banana3 || Json.Str(cfg,"imageProtocol")!="gemini" || String.IsNullOrWhiteSpace(key))throw new Exception("请在主窗口选择 API · Banana 3 并配置密钥。");
                VerifyTarget();
                if(MessageBox.Show(this,"将整张画面发送到当前 API 分层，可能计费。继续吗？",Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
                VerifyTarget();
                Ready();var root=Json.Str(cfg,"outputDirectory");if(String.IsNullOrWhiteSpace(root))root=host.FilePath("outputs");
                var text=prompt.Text.Trim();var image=Json.Str(snapshot,"image");var meta=(Map)snapshot["meta"];
                ownJob=host.job=new CancellationTokenSource(TimeSpan.FromMinutes(11));var token=ownJob.Token;
                running=true;validating=false;CancelAim();Highlight(0);host.jobClock.Restart();elapsed.Start();Sync();info.Text="正在提交云端分层…";host.Status(info.Text,"layering");
                var dir=await Task.Run(()=>host.api.LayerFiles(cfg,key,text,image,root,token),token);
                token.ThrowIfCancellationRequested();if(IsDisposed)return;
                validating=true;info.Text="已收到结果，正在检查图层尺寸和透明度…";
                var docSize=new Size(Convert.ToInt32(meta["docWidth"]),Convert.ToInt32(meta["docHeight"]));var sourceSize=source.Size;
                using(var next=await Task.Run(()=>new LayerPreview(dir,docSize,sourceSize,token),token)){
                    token.ThrowIfCancellationRequested();if(IsDisposed)return;
                    SetFiles(next);
                }
                if(composite==null)throw new Exception("图层预览失败，文件已保存到 "+dir);
                info.Text=files.Length+" 个图层已就绪 · "+(int)host.jobClock.Elapsed.TotalSeconds+" 秒 · "+dir;host.Status("分层已完成，打开智能分层查看","layer-ready");
            }catch(Exception ex){if(!IsDisposed){bool cancelled=ex is OperationCanceledException;info.Text=(cancelled?"任务已取消或超时，未自动重发。":ex.Message)+(files.Length>0?" · 当前显示已有结果":"");if(running)host.Status(info.Text,cancelled?"layer-cancel":"layer-error");}}
            finally{if(running){elapsed.Stop();host.jobClock.Stop();if(host.job==ownJob)host.job=null;ownJob.Dispose();ownJob=null;running=false;if(!IsDisposed)host.Status();}if(!IsDisposed)Sync();}
        }
        void Place(object sender,EventArgs e){
            try{
                Ready();var selected=files.Where((f,i)=>layers.GetItemChecked(files.Length-1-i)).ToArray();if(selected.Length==0)return;
                VerifyTarget();host.placing=true;host.UpdateBridgeActivity();
                try{FillCapture.ImportLayers((Map)snapshot["meta"],selected);FinishImport("已回填 "+selected.Length+" 个图层");}finally{host.placing=false;host.UpdateBridgeActivity();}
            }catch(Exception ex){info.Text=ex.Message;}finally{Sync();}
        }
        protected override void Dispose(bool disposing){if(disposing){StopDirect();frameClock.Dispose();idleRelease.Dispose();elapsed.Dispose();tip.Dispose();ClearDraft();ReleasePreviews();ClearHover();canvas.Image=null;if(source!=null)source.Dispose();if(composite!=null)composite.Dispose();}base.Dispose(disposing);}
    }
}
}

