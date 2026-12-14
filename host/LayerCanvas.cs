using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace PSAICanvas {
public sealed partial class FillBar {
    sealed partial class LayerStudioPage {
        enum Tool { None, Edit, Color }
        Tool tool;
        Panel header,editor,palette,layerSheet,confirmation;
        Button[] quick;
        Button extent;bool wider;
        Button stop,closeEdit,closeColor,closeSheet;
        PictureBox thumbnail;
        Label hint,subjectTitle;
        Button moreTools;bool expandedTools;
        Color surface=Color.FromArgb(38,38,40);
        int Px(int v){return (int)Math.Round(v*DeviceDpi/96.0);}
        static GraphicsPath Round(Rectangle r,int radius){
            var p=new GraphicsPath();int d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
            if(d<2){p.AddRectangle(r);return p;}
            p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
            p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
        }
        sealed class CanvasButton : Button {
            public string Icon;
            public bool Active;
            bool hover;
            public CanvasButton(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;DoubleBuffered=true;}
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                Color ink=!Enabled?Color.Gray:Active?Color.White:ForeColor;
                g.Clear(Active && Enabled?(hover?Color.FromArgb(43,147,255):Color.FromArgb(10,120,245)):hover && Enabled?Color.FromArgb(73,73,77):BackColor);
                if(Icon==null){TextRenderer.DrawText(g,Text,Font,ClientRectangle,ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);}
                else{
                    var state=g.Save();float s=DeviceDpi/96f;g.TranslateTransform(Width/2f-10*s,Height/2f-10*s);g.ScaleTransform(s,s);
                    using(var p=new Pen(ink,1.5f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                        switch(Icon){
                        case "back":g.DrawLines(p,new[]{new Point(12,4),new Point(6,10),new Point(12,16)});break;
                        case "refresh":g.DrawArc(p,3,3,14,14,-42,298);g.DrawLines(p,new[]{new Point(16,2),new Point(16,7),new Point(11,7)});break;
                        case "edit":g.DrawPolygon(p,new[]{new Point(3,17),new Point(4,13),new Point(14,3),new Point(17,6),new Point(7,16)});g.DrawLine(p,12,5,15,8);break;
                        case "extract":p.DashStyle=DashStyle.Dot;g.DrawRectangle(p,2,2,12,12);p.DashStyle=DashStyle.Solid;g.DrawRectangle(p,7,7,10,10);break;
                        case "color":g.DrawBezier(p,10,18,-1,18,-1,2,10,2);g.DrawBezier(p,10,2,20,2,21,14,14,12);g.DrawBezier(p,14,12,9,11,15,18,10,18);foreach(var pt in new[]{new Point(5,10),new Point(8,6),new Point(13,6)})g.DrawEllipse(p,pt.X,pt.Y,1,1);break;
                        case "remove":g.DrawLine(p,3,5,17,5);g.DrawLine(p,8,2,12,2);g.DrawLines(p,new[]{new Point(5,5),new Point(6,17),new Point(14,17),new Point(15,5)});g.DrawLine(p,9,8,9,14);g.DrawLine(p,11,8,11,14);break;
                        case "close":g.DrawLine(p,5,5,15,15);g.DrawLine(p,5,15,15,5);break;
                        case "add":g.DrawLine(p,4,10,16,10);g.DrawLine(p,10,4,10,16);break;
                        case "send":g.DrawLine(p,3,10,17,10);g.DrawLines(p,new[]{new Point(11,4),new Point(17,10),new Point(11,16)});break;
                        }
                    }g.Restore(state);
                }
                if(Focused && ShowFocusCues)g.DrawEllipse(Pens.SkyBlue,3,3,Width-7,Height-7);
            }
        }
        CanvasButton ButtonOn(Control parent,string text,EventHandler fn,string icon=null,bool primary=false){
            var b=new CanvasButton{Text=text,AccessibleName=text,Icon=icon,Active=primary,BackColor=Color.FromArgb(49,49,52),ForeColor=Color.White,Font=Font};
            b.Click+=fn;parent.Controls.Add(b);if(icon!=null)tip.SetToolTip(b,text);return b;
        }
        Panel Card(){var p=new Panel{BackColor=surface,Visible=false};canvas.Controls.Add(p);return p;}
        Label Caption(Control parent,string text){var c=new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};parent.Controls.Add(c);return c;}
        void BuildCanvas(){
            Font=new Font("Microsoft YaHei UI",9f);header=new Panel{BackColor=surface};
            canvas.Dock=DockStyle.None;Controls.Add(canvas);Controls.Add(header);
            back=ButtonOn(header,"退出",delegate{host.ReturnToBar();});
            back.ForeColor=Color.FromArgb(134,197,255);back.BackColor=surface;
            moreTools=ButtonOn(header,"智能编辑  ▾",delegate{expandedTools=!expandedTools;Sync();});
            moreTools.BackColor=surface;tip.SetToolTip(moreTools,"更新画面、云端识名和整图分层");
            get=ButtonOn(header,"更新画面",CaptureSource,"refresh");
            detect=ButtonOn(header,"识别名称",delegate{DetectObjects();});
            tip.SetToolTip(detect,"使用 AI 识别物体名称，会先确认费用");
            cloudTab=ButtonOn(header,"整图分层",delegate{
                EndBrush();sheetOpen=!sheetOpen;SetTool(Tool.None);if(sheetOpen && files.Length==0)prompt.Focus();
            });
            stop=ButtonOn(header,"取消任务",delegate{if(ownJob!=null)ownJob.Cancel();Sync();});
            info.Dock=DockStyle.None;info.Padding=Padding.Empty;info.ForeColor=Color.FromArgb(183,183,190);header.Controls.Add(info);
            tip.SetToolTip(back,"返回主栏 · Esc");
            quick=new Button[]{
                ButtonOn(canvas,"编辑",delegate{SetTool(tool==Tool.Edit?Tool.None:Tool.Edit);},"edit"),
                ButtonOn(canvas,"提取到 Photoshop 新图层",Extract,"extract"),
                ButtonOn(canvas,"改色",delegate{SetTool(tool==Tool.Color?Tool.None:Tool.Color);},"color"),
                ButtonOn(canvas,"移除并补全背景",delegate{BeginRepair(true);},"remove")};
            editor=Card();palette=Card();layerSheet=Card();confirmation=Card();
            subjectTitle=Caption(editor,"所选物体");subjectTitle.ForeColor=Color.FromArgb(130,193,255);
            instruction=new TextBox{Multiline=true,BorderStyle=BorderStyle.None,BackColor=surface,ForeColor=Color.White,AccessibleName="物体编辑指令"};editor.Controls.Add(instruction);
            instruction.Font=new Font(Font.FontFamily,10f);
            hint=Caption(editor,"描述想对这个物体做的修改…");hint.ForeColor=Color.Silver;hint.Click+=delegate{instruction.Focus();};hint.BringToFront();
            instruction.TextChanged+=delegate{hint.Visible=instruction.TextLength==0 && !instruction.Focused;};
            instruction.GotFocus+=delegate{hint.Hide();};instruction.LostFocus+=delegate{hint.Visible=instruction.TextLength==0;};
            closeEdit=ButtonOn(editor,"收起编辑",delegate{SetTool(Tool.None);},"close");
            attach=ButtonOn(editor,"添加参考图",AttachReference,"add");
            thumbnail=new PictureBox{SizeMode=PictureBoxSizeMode.Zoom,Visible=false,Cursor=Cursors.Hand};editor.Controls.Add(thumbnail);thumbnail.Click+=delegate{ClearReference();};tip.SetToolTip(thumbnail,"移除参考图");
            extent=ButtonOn(editor,"仅原轮廓",delegate{SetExtent(!wider);});
            tip.SetToolTip(extent,"换造型时允许超出原轮廓 · 虚线内可能发生变化");
            submit=ButtonOn(editor,"应用",delegate{SubmitEdit();},null,true);
            tip.SetToolTip(submit,"提交编辑 · 可能计费");submit.AccessibleName="应用编辑，可能计费";
            hex=new TextBox{Text="#008B91",BorderStyle=BorderStyle.None,BackColor=surface,ForeColor=Color.White,AccessibleName="HEX 色值"};palette.Controls.Add(hex);
            eyedrop=ButtonOn(palette,"吸管",delegate{sampleColor=!sampleColor;CancelAim();Highlight(0);canvas.Cursor=sampleColor?Cursors.Cross:Cursors.Default;canvas.Invalidate();info.Text=sampleColor?"单击画面取色 · Esc 取消":"已取消取色";});
            previewColor=ButtonOn(palette,"预览改色",delegate{Recolor();},null,true);
            closeColor=ButtonOn(palette,"收起改色",delegate{SetTool(Tool.None);},"close");
            discard=ButtonOn(confirmation,"返回选区",delegate{if(moving)CancelMove();else DropPreview();Sync();info.Text=stale?"请更新画面":"拖动物体 · 拉角缩放";});
            placeEdit=ButtonOn(confirmation,"回填到 PS 新图层",delegate(object sender,EventArgs args){if(moving)ConfirmMove();else PlaceObject(sender,args);},null,true);
            keepEdit=ButtonOn(confirmation,"继续编辑",delegate{KeepEdit();});
            undoEdit=ButtonOn(header,"撤销上步",delegate{UndoEdit();});
            commitEdits=ButtonOn(header,"回填全部",delegate{CommitDraft(false);},null,true);
            cloudTitle=Caption(layerSheet,"整图分层要求（可选）");chargeNote=Caption(layerSheet,"Banana 3 · 上传整张画面，可能计费");chargeNote.ForeColor=Color.Silver;
            closeSheet=ButtonOn(layerSheet,"收起分层",delegate{sheetOpen=false;Sync();},"close");
            prompt.AccessibleName="整图分层要求";prompt.BorderStyle=BorderStyle.None;layerSheet.Controls.Add(prompt);
            run=ButtonOn(layerSheet,"开始整图分层",Generate,null,true);
            resultTitle=Caption(layerSheet,"结果图层");layers.BackColor=surface;layerSheet.Controls.Add(layers);
            compare=ButtonOn(layerSheet,"查看原图",delegate{ShowImage(canvas.Image!=source);});apply=ButtonOn(layerSheet,"回填图层",Place,null,true);
            canvas.AccessibleName="智能分层预览";
            Resize+=delegate{LayoutCanvas();};LayoutCanvas();
        }
        void ClearReference(){
            SetExtent(false);referenceUrl=null;var old=thumbnail.Image;thumbnail.Image=null;if(old!=null)old.Dispose();thumbnail.Hide();attach.Show();
        }
        void AttachReference(object sender,EventArgs args){
            using(var dialog=new OpenFileDialog{Filter="图片|*.png;*.jpg;*.jpeg;*.webp"}){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    if(new FileInfo(dialog.FileName).Length>30*1024*1024)throw new Exception("单张参考图不能超过 30 MB");
                    SetReference(File.ReadAllBytes(dialog.FileName));
                }catch(Exception ex){info.Text=ex.Message;}
            }
        }
        void SetReference(byte[] bytes){
                    var url=ApiClient.DataUrl(bytes);
                    Bitmap thumb;
                    try{using(var ms=new MemoryStream(bytes))using(var im=Image.FromStream(ms)){
                        double s=80.0/Math.Max(im.Width,im.Height);thumb=new Bitmap(im,Math.Max(1,(int)(im.Width*s)),Math.Max(1,(int)(im.Height*s)));
                    }}catch(ArgumentException){thumb=SystemIcons.Information.ToBitmap();}
                    ClearReference();thumbnail.Image=thumb;thumbnail.Show();attach.Hide();referenceUrl=url;SetExtent(true);instruction.Focus();
        }
        void SetTool(Tool next){
            tool=next;sampleColor=false;CancelAim();Highlight(0);canvas.Cursor=Cursors.Default;Sync();
            if(next==Tool.Edit)instruction.Focus();if(next==Tool.Color){hex.Focus();hex.SelectAll();}
        }
        void Box(Control c,int x,int y,int w,int h,int radius=0){
            var next=new Rectangle(x,y,Math.Max(1,w),Math.Max(1,h));
            if(c.Bounds==next && (radius==0 || c.Region!=null))return;
            bool resize=c.Size!=next.Size;c.Bounds=next;
            if(radius>0 && (resize || c.Region==null))using(var path=Round(c.ClientRectangle,Px(radius)))c.Region=new Region(path);
        }
        void LayoutCanvas(){
            int w=ClientSize.Width,h=ClientSize.Height,t=Px(46),b=Px(30),gap=Px(6);
            if(canvas.Direct){
                Box(canvas,0,0,w,h);w=Math.Min(w-Px(20),Px(expandedTools || undoEdit.Visible?560:running?438:364));
                Box(header,(ClientSize.Width-w)/2,h-t-Px(14),w,t,23);header.BringToFront();
            }else{Box(header,0,0,w,t);Box(canvas,0,t,w,h-t-Px(8));}
            bool narrow=w<Px(395) && (detect.Visible || undoEdit.Visible);
            Box(moreTools,Px(9),Px(8),Px(narrow?42:88),b,15);
            moreTools.Text=narrow?(expandedTools?"收起":"编辑"):moreTools.Enabled?(expandedTools?"智能编辑  ▴":"智能编辑  ▾"):"智能编辑";
            Box(back,w-Px(58),Px(8),Px(48),b,15);
            Box(get,back.Left-(get.Visible?b+gap:0),Px(8),b,b,15);
            Box(cloudTab,get.Left-gap-Px(narrow?74:84),Px(8),Px(narrow?74:84),b,15);
            Box(detect,cloudTab.Left-gap-Px(narrow?74:84),Px(8),Px(narrow?74:84),b,15);Box(stop,get.Left-Px(94),Px(8),Px(88),b,15);
            Box(commitEdits,get.Left-gap-Px(94),Px(8),Px(94),b,15);
            Box(undoEdit,commitEdits.Left-gap-Px(76),Px(8),Px(76),b,15);
            int limit=undoEdit.Visible?undoEdit.Left:running?stop.Left:detect.Visible?detect.Left:cloudTab.Visible?cloudTab.Left:get.Visible?get.Left:back.Left;
            info.Visible=limit-moreTools.Right>Px(45);
            Box(info,moreTools.Right+gap,0,limit-moreTools.Right-gap*2,t);
            info.TextAlign=ContentAlignment.MiddleCenter;
            PositionQuick();
        }
        void PositionQuick(){
            int w=canvas.Width,h=canvas.Height,g=Px(5),m=Px(10),s=Px(32),a=Px(14);
            if(canvas.Direct)h=Math.Min(h,header.Top);
            int cardW=Math.Min(w-2*m,Px(320)),cardH=tool==Tool.Edit?Px(144):tool==Tool.Color?Px(54):0;
            if(map!=null && picked.Count>0 && (quick[0].Visible || editor.Visible)){
                var v=View();var bounds=selectedBounds;
                int left=v.Left+bounds.Left*v.Width/map.w,right=v.Left+bounds.Right*v.Width/map.w;
                int top=v.Top+bounds.Top*v.Height/map.h,bottom=v.Top+bounds.Bottom*v.Height/map.h;
                if(tool==Tool.Edit && wider){var expanded=ImageRect(ExpandedArea());top=expanded.Top;bottom=expanded.Bottom;}
                int bh=editor.Visible?0:Px(40);
                if(tool==Tool.Edit){
                    int free=(h-bottom>=2*m+bh+g+Px(126)?h-bottom:top)-2*m-bh-g;
                    if(free>=Px(126))cardH=Math.Min(cardH,free);
                }
                int height=bh+(cardH>0 && bh>0?g:0)+cardH;
                int x=(left+right-cardW)/2,y=bottom+m;
                if(v.Width>=cardW+2*m)x=Math.Max(v.Left+m,Math.Min(x,v.Right-cardW-m));
                if(y+height>h-m || (top>=2*m+bh+g+Px(126) && h-bottom<2*m+bh+g+Px(126))){
                    if(top>=height+2*m)y=top-height-m;
                    else if(Math.Max(w-right,left)>=cardW+2*m){x=w-right>left?right+m:left-cardW-m;y=(top+bottom-height)/2;}
                    else y=top>h-bottom?m:h-height-m;
                }
                x=Math.Max(m,Math.Min(x,w-cardW-m));y=Math.Max(m,Math.Min(y,h-height-m));
                if(editor.Visible && Math.Max(w-right,left)>=cardW+2*m){
                    x=Math.Max(m,Math.Min(w-cardW-m,left>=w-right?left-cardW-m:right+m));
                    y=Math.Max(m,Math.Min(h-height-m,(top+bottom-height)/2));
                }
                for(int i=0;i<4;i++){
                    int x0=x+(cardW+g)*i/4,x1=x+(cardW+g)*(i+1)/4-g;
                    Box(quick[i],x0,y,x1-x0,bh,19);
                }
                int cy=bh==0?y:y+bh+g;
                if(tool==Tool.Edit){
                    Box(editor,x,cy,cardW,cardH,18);Box(closeEdit,cardW-s-g,g,s,s,16);
                    Box(subjectTitle,a,g,cardW-s-a-g,s);
                    Box(instruction,a,Px(40),cardW-2*a,cardH-Px(92));Box(hint,a,Px(40),cardW-2*a,Px(22));
                    Box(attach,m,cardH-s-m,s,s,16);Box(thumbnail,m,cardH-Px(48),Px(42),Px(42),9);
                    Box(extent,(cardW-Px(114))/2,cardH-s-m,Px(114),s,16);
                    Box(submit,cardW-Px(74)-m,cardH-s-m,Px(74),s,16);
                }else if(tool==Tool.Color){
                    Box(palette,x,cy,cardW,cardH,18);Box(hex,a,(cardH-hex.PreferredHeight)/2,Px(75),hex.PreferredHeight);
                    Box(closeColor,cardW-s-m,(cardH-s)/2,s,s,16);Box(previewColor,closeColor.Left-g-Px(86),(cardH-s)/2,Px(86),s,16);
                    Box(eyedrop,hex.Right+g,(cardH-s)/2,previewColor.Left-hex.Right-g*2,s,16);
                }
            }
            int sw=Math.Min(w-2*m,Px(298));
            int sheetY=m;
            int sh=Math.Min(h-m-sheetY,files.Length==0?Px(212):Px(250));
            Box(layerSheet,w-sw-m,sheetY,sw,sh,18);Box(closeSheet,sw-s-g,g,s,s,16);
            Box(cloudTitle,a,g,sw-2*a-s,s);Box(resultTitle,a,g,sw-2*a-s,s);
            Box(prompt,a,Px(44),sw-2*a,sh-Px(128));Box(chargeNote,a,sh-Px(78),sw-2*a,Px(26));
            Box(run,a,sh-s-a,sw-2*a,s,16);Box(layers,a,Px(44),sw-2*a,sh-Px(104));
            Box(compare,a,sh-s-a,Px(94),s,16);Box(apply,compare.Right+g,sh-s-a,sw-compare.Right-g-a,s,16);
            Box(confirmation,(w-sw)/2,moving && ImageRect(dest).Bottom>h-Px(80)?Px(12):h-Px(68),sw,Px(52),20);
            Box(discard,m,m,Px(72),s,16);Box(keepEdit,discard.Right+g,m,Px(80),s,16);
            Box(placeEdit,keepEdit.Right+g,m,sw-keepEdit.Right-g-m,s,16);
            if(canvas.Direct && host.studioOpen)ClipWidgets();
        }
        Rectangle selectedBounds;
        void SyncObjects(bool local){
            if(picked.Count==0){tool=Tool.None;subjectTitle.Text="所选物体";}
            bool active=local && !moving && !stale && picked.Count>0 && editResult==null && !running && !sheetOpen;
            if(!active){sampleColor=false;canvas.Cursor=Cursors.Default;}
            if(active)selectedBounds=map.BoundsOf(picked);
            undoEdit.Visible=commitEdits.Visible=edits.Count>0 && !running && !moving && editResult==null && !stale;
            commitEdits.Text="回填 "+edits.Count+" 步";
            bool toolsAvailable=edits.Count==0 && !stale && !moving && !running && editResult==null;
            moreTools.Enabled=toolsAvailable;
            get.Visible=stale || (toolsAvailable && expandedTools);
            cloudTab.Visible=(expandedTools || files.Length>0 || sheetOpen) && edits.Count==0 && !stale && !moving && !running && editResult==null;detect.Visible=cloudTab.Visible && local;detect.Enabled=source!=null && !stale;
            detect.Text=objects.Count==0?"云端识名":"重新识别";
            closeSheet.Visible=true;
            for(int i=0;i<4;i++){
                quick[i].Visible=active && tool!=Tool.Edit;
                ((CanvasButton)quick[i]).Active=(i==0 && tool==Tool.Edit)||(i==2 && tool==Tool.Color);
                quick[i].Invalidate();
            }
            editor.Visible=active && tool==Tool.Edit;palette.Visible=active && tool==Tool.Color;
            confirmation.Visible=(moving || editResult!=null) && !running;
            keepEdit.Enabled=placeEdit.Enabled=!stale && (!moving || backgroundPatch!=null);
            placeEdit.Text=moving?(backgroundPatch==null?"补背景中…":"确认变换"):edits.Count==0?"回填到 PS":"全部回填";
            discard.Text=moving?"取消":"返回选区";
            LayoutCanvas();canvas.Invalidate();
        }
    }
}
}

