using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace PSAICanvas {
public sealed partial class FillBar {
    int contextRows,sceneRevision,lastSceneDocument,lastSceneCount;
    DateTime lastSceneAt;
    bool contextInput,sceneModal,sceneWriting;
    Map toolScene;
    string modalTool="";
    bool sceneDialog;
    bool NativeCrop {get{return previewIndicator && !sceneDialog && canvasWindow==photoshop && !String.IsNullOrEmpty(canvasTitle);}}
    void ChangePreview(bool active){
        if(previewIndicator==active)return;
        previewIndicator=active;sceneRevision++;PublishTools();
    }
    void PublishTools(){
        if(!initialized || closing || !taskbarResting || studioOpen)return;
        var display=toolScene;
        if(NativeCrop)display=new Map{{"kind","crop"},{"preview",true},{"docName",canvasTitle}};
        else if(sceneModal && modalTool=="transform")display=new Map{{"kind","transform"}};
        else if(sceneModal && modalTool=="text" && Json.Str(toolScene??new Map(),"kind")!="text")display=new Map{{"kind","text"},{"mixed",true}};
        Post(new{contextTools=display,sceneRevision=sceneRevision,sceneModal=sceneModal && !NativeCrop,modalTool=modalTool});
    }
    void InvalidateSceneTitle(string title){
        if(toolScene!=null && title!=Json.Str(toolScene,"docName")){lastSceneDocument=0;SetScene(null);}
    }
    void SetScene(Map next){
        if(next!=null && (!new[]{"text","pixel","selection","shape","mask","crop"}.Contains(Json.Str(next,"kind")) || !next.ContainsKey("docId") || !next.ContainsKey("layerId")))next=null;
        if(Json.Encode(next)==Json.Encode(toolScene))return;
        toolScene=next;sceneRevision++;PublishTools();
    }
    // Notifications can invalidate display state but never execute a command.
    void ReceiveScene(Map data){
        int activeId;
        if(Int32.TryParse(Json.Str(data,"activeId"),out activeId) && activeId>=0){
            lastSceneAt=DateTime.UtcNow;lastSceneDocument=activeId;
            int count;if(Int32.TryParse(Json.Str(data,"docCount"),out count))lastSceneCount=count;
            if(placementPolling.ObserveDocument(activeId,Json.Bool(data,"topologyChanged")))lastPlacement=DateTime.MinValue;
        }
        if(data.ContainsKey("modal")){
            bool next=Json.Bool(data,"modal");
            string tool=Json.Str(data,"tool").ToLowerInvariant();
            bool dialog=Json.Bool(data,"dialog");
            string mode=!next || dialog?"":new[]{"trnf","freetransform","transform","transformtool"}.Contains(tool)?"transform":
                new[]{"txtl","typecreateoredittool","text","type"}.Contains(tool)?"text":tool=="crop"?"crop":"";
            if(sceneModal==next && modalTool==mode && sceneDialog==dialog)return;
            sceneDialog=dialog;modalTool=mode;sceneModal=next;sceneRevision++;PublishTools();
            if(!sceneModal)indicatorVisit.Reset();
            return;
        }
        if(sceneModal && Json.Bool(data,"idleSnapshot") && data.ContainsKey("scene")){
            sceneDialog=false;sceneModal=false;modalTool="";sceneRevision++;indicatorVisit.Reset();PublishTools();
        }
        if(sceneModal || !data.ContainsKey("scene") || sceneWriting || placing || capturingReference)return;
        var scene=data["scene"] as Map;
        if(scene!=null && !String.IsNullOrEmpty(canvasTitle) && Json.Str(scene,"docName")!=canvasTitle){indicatorVisit.Reset();return;}
        if(scene!=null && !previewIndicator){var flags=Json.Str(scene,"flags");if(new[]{"00","10","01","11"}.Contains(flags))PublishCanvasFlags(flags);}
        SetScene(scene);
    }
    static string SceneError(Exception error){
        if(error is PhotoshopBusyException)return "Photoshop 正忙，请稍后再试";
        foreach(var text in new[]{"请在 PS 选项栏完成此操作","请先完成当前 Photoshop 操作","画布已变化，请重新选择","混合样式请在 PS 中局部修改","请输入有效数值","仅可移除解锁像素图层中的选区"})
            if(error.Message.Contains(text))return text;
        if(error.Message.Contains("目标已改变"))return "图层已切换，请重新选择";
        return "操作未完成，请检查图层锁定和当前工具";
    }
    async Task<object> RunSceneCommandAsync(Map data){
        if(!sceneModal || NativeCrop)return RunSceneCommand(data);
        string tool=modalTool,action=Json.Str(data,"action");int revision=Convert.ToInt32(data["revision"]);
        var main=photoshop;int pid=photoshopPid;string title=PhotoshopWindow.Title(main);
        var until=DateTime.UtcNow.AddMilliseconds(900);
        Func<bool> valid=()=>{
            var front=GetForegroundWindow();
            return !IsDisposed && !closing && !preparingUpdate && Visible && taskbarResting && !pendingResting.HasValue &&
                sceneModal && !sceneDialog && !previewIndicator && !studioOpen && !dragging && !resizing && !contextInput &&
                !PropertiesLocked && !placing && !capturingReference && canvasRead==null && !PhotoshopScriptGate.Executing &&
                sceneRevision==revision && modalTool==tool && startupMode.AllowPhotoshopReads && !startupMode.IsDiagnostic &&
                main==photoshop && PhotoshopWindow.IsMain(main,pid) && IsWindowEnabled(main) && (front==main || front==Handle) &&
                title.Length>0 && PhotoshopWindow.Title(main)==title && DateTime.UtcNow<until &&
                !new[]{1,2,4,13,16,17,18,27,32}.Any(k=>GetAsyncKeyState(k)<0);
        };
        if(sceneWriting || !valid() || ContextModal.Labels(tool,action).Length==0)throw new InvalidOperationException("请先完成当前 Photoshop 操作");
        sceneWriting=true;
        try{
            // Keep provider calls off the host's UI thread. Recheck the exact
            // modal session on that thread immediately before native invocation.
            bool ok=await Task.Run(()=>ContextModal.TryInvoke(main,pid,tool,action,()=>(bool)Invoke(valid)));
            if(!ok)throw new InvalidOperationException("请在 PS 选项栏完成此操作");
            return new{revision=sceneRevision};
        }finally{sceneWriting=false;indicatorVisit.Reset();}
    }
    object RunSceneCommand(Map data){
        string command=Json.Str(data,"action");
        if(command=="finishCrop" || command=="cancelCrop"){
            int revision=Convert.ToInt32(data["revision"]);
            Func<bool> canFinish=()=>{
                IntPtr window=GetForegroundWindow();
                return NativeCrop && taskbarResting && Visible && !pendingResting.HasValue && !closing && !preparingUpdate &&
                    revision==sceneRevision && !PropertiesLocked && !contextInput && !studioOpen && !dragging && !resizing && !sceneWriting &&
                    startupMode.AllowPhotoshopReads && (window==photoshop || window==Handle) && PhotoshopWindow.IsMain(photoshop,photoshopPid) &&
                    !new[]{1,2,4,13,16,17,18,27,32}.Any(key=>GetAsyncKeyState(key)<0) &&
                    PhotoshopEditingState.AllowsCrop(PhotoshopEditingState.Inspect((uint)photoshopPid),focusGuard.IsFocused);
            };
            if(!canFinish() || !CropCommit.Finish(photoshop,canvasTitle,canFinish,null,command=="cancelCrop"))throw new InvalidOperationException("请先完成当前 Photoshop 操作");
            ChangePreview(false);indicatorVisit.Reset();return true;
        }
        if(!taskbarResting || pendingResting.HasValue || !Visible || sceneWriting || PropertiesLocked || sceneModal || previewIndicator || studioOpen || dragging || resizing || canvasRead!=null || !IsWindowEnabled(photoshop) || !startupMode.AllowPhotoshopReads)throw new InvalidOperationException("请先完成当前 Photoshop 操作");
        var front=GetForegroundWindow();
        if((front!=photoshop && front!=Handle && front!=canvasWindow) || toolScene==null || Convert.ToInt32(data["revision"])!=sceneRevision)throw new InvalidOperationException("画布已变化，请重新选择");
        var action=Json.Str(data,"action");string arg=Json.Str(data,"value");
        if(arg.Length>256)throw new InvalidOperationException("输入过长");
        var target=toolScene;sceneWriting=true;
        try {
            if(action=="place" && Json.Str(target,"kind")=="pixel"){
                using(var open=new OpenFileDialog{Title="添加图像",Filter="图像|*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.psd;*.psb;*.webp",Multiselect=false}){
                    if(open.ShowDialog(this)!=DialogResult.OK)return null;arg=open.FileName;
                }
            }
            if(target!=toolScene || closing || sceneModal || placing || PropertiesLocked)throw new InvalidOperationException("画布已变化，请重新选择");
            var reply=Photoshop.SceneCommand(target,action,arg);
            if(reply.ContainsKey("fonts"))return reply;
            var flags=Json.Str(reply,"flags");if(flags.Length==2)PublishCanvasFlags(flags);
            SetScene(reply);lastPropertiesContext=null;propertiesContextReadAt=DateTime.MinValue;
            return new{revision=sceneRevision};
        }finally{sceneWriting=false;indicatorVisit.Reset();}
    }
}
public static partial class Photoshop {
    internal static Map InspectTools(IntPtr window,Func<bool> current){
        string script="(function(){"+SceneStringify+SceneRead+"return j(read());})()";
        var result=InspectIndicator(window,current,script);return String.IsNullOrEmpty(result)?null:Json.Object(result);
    }
    internal static Map SceneCommand(Map target,string action,string arg){
        var request=new{docId=Convert.ToInt32(target["docId"]),layerId=Convert.ToInt32(target["layerId"]),kind=Json.Str(target,"kind"),action=action,value=arg};
        return (Map)Run("var req="+QuoteRequest(request)+";\n"+SceneRead+SceneWrite);
    }
    static string QuoteRequest(object data){return Json.Encode(data).Replace("\u2028","\\u2028").Replace("\u2029","\\u2029");}
    const string SceneRead=@"
var s=stringIDToTypeID,c=charIDToTypeID;
function prop(name){var ref=new ActionReference();ref.putProperty(s('property'),s(name));ref.putEnumerated(s('document'),s('ordinal'),s('targetEnum'));return executeActionGet(ref);}
function layerInfo(){var r=new ActionReference();r.putEnumerated(s('layer'),s('ordinal'),s('targetEnum'));return executeActionGet(r);}
function rgb(info){function hex(k){return ('0'+Math.max(0,Math.min(255,Math.round(info.getDouble(s(k))))).toString(16)).slice(-2);}return '#'+hex('red')+hex('grain')+hex('blue');}
function read(){
 if(!app.documents.length)return {flags:'--'};
 var doc=app.activeDocument,l=doc.activeLayer,selected=false,crop=app.currentTool==='cropTool',mask=false;
 try{selected=!!doc.selection.bounds;}catch(e){}
 var out={docId:doc.id,docName:doc.name,layerId:l.id,flags:(selected?'1':'0')+(crop?'1':'0'),kind:''};
 try{if(prop('targetLayersIDs').getList(s('targetLayersIDs')).count!==1)return out;}catch(e){return out;}
 var q=layerInfo();
 try{if(q.getBoolean(s('hasUserMask'))){
  var channels=q.getList(s('targetChannels'));
  if(channels.count===1){var channel=channels.getReference(0);
   if(channel.getForm()===ReferenceFormType.INDEX){var mr=new ActionReference();mr.putProperty(s('property'),s('itemIndex'));mr.putEnumerated(c('Chnl'),c('Chnl'),c('Msk '));mask=channel.getIndex()===executeActionGet(mr).getInteger(s('itemIndex'));}
   else if(channel.getForm()===ReferenceFormType.ENUMERATED)mask=channel.getEnumeratedValue()===s('mask');
  }
 }}catch(e){}
 if(crop)out.kind='crop';else if(selected)out.kind='selection';else if(mask){out.kind='mask';
  try{out.density=Math.round(q.getInteger(s('userMaskDensity'))*100/255);out.feather=q.getDouble(s('userMaskFeather'));}catch(e){}
 }else if(q.hasKey(s('textKey'))){out.kind='text';out.ppi=Number(doc.resolution);var t=l.textItem;
  try{var key=q.getObjectValue(s('textKey'));out.mixed=key.getList(s('textStyleRange')).count>1;}catch(e){out.mixed=true;}
  try{out.fontId=t.font;var f=app.fonts.getByName(t.font);out.font=f.family;out.face=f.style;}catch(e){}
  try{out.size=Number(t.size.as('pt'));out.color='#'+t.color.rgb.hexValue;}catch(e){}
  try{out.vertical=Number(t.verticalScale);out.tracking=Number(t.tracking);out.leading=t.useAutoLeading?'自动':Number(t.leading.as('pt'));}catch(e){}
  try{var alignment=t.justification;out.align='other';if(alignment===Justification.LEFT)out.align='left';else if(alignment===Justification.RIGHT)out.align='right';else if(alignment===Justification.CENTER)out.align='center';}catch(e){}
 }else if(q.getInteger(s('layerKind'))===4){out.kind='shape';
  try{out.fill=rgb(q.getList(s('adjustment')).getObjectValue(0).getObjectValue(s('color')));}catch(e){}
  try{var st=q.getObjectValue(s('AGMStrokeStyleInfo'));out.width=st.getUnitDoubleValue(s('strokeStyleLineWidth'));out.dash=st.getList(s('strokeStyleLineDashSet')).count>0;
   if(st.getBoolean(s('strokeEnabled')))out.stroke=rgb(st.getObjectValue(s('strokeStyleContent')).getObjectValue(s('color')));}catch(e){}
  try{var orig=q.getList(s('keyOriginType'));if(orig.count===1)out.radius=orig.getObjectValue(0).getObjectValue(s('keyOriginRRectRadii')).getUnitDoubleValue(s('topLeft'));}catch(e){}
 }else if(l.typename==='ArtLayer' && (l.kind===LayerKind.NORMAL || l.kind===LayerKind.SMARTOBJECT))out.kind='pixel';
 return out;
}
";
    const string SceneWrite=@"
var now=read(),a=req.action,v=req.value,doc=app.activeDocument,l=doc.activeLayer,selection=doc.selection;
if(now.docId!==req.docId || now.layerId!==req.layerId || now.kind!==req.kind || !now.kind)throw Error('目标已改变');
function num(min,max,integer){var n=Number(v);if(!/^[+-]?(\d+\.?\d*|\.\d+)$/.test(v)||!isFinite(n)||n<min||n>max||(integer&&n!==Math.round(n)))throw Error('请输入有效数值');return n;}
function typeMeasure(min,max){
 // Keep unqualified values compatible with earlier point-based commands.
 var px=/px$/i.test(v);
 if(px)v=v.slice(0,-2);
 var n=num(0,Number.MAX_VALUE);
 if(px)n=n*72/now.ppi;
 if(!isFinite(n)||n<min||n>max)throw Error('请输入有效数值');
 return UnitValue(n,'pt');
}
function solid(){if(!/^#[A-Fa-f0-9]{6}$/.test(v))throw Error('颜色无效');var color=new SolidColor();color.rgb.hexValue=v.slice(1);return color;}
function colorInfo(){var d=new ActionDescriptor(),co=solid().rgb;d.putDouble(c('Rd  '),co.red);d.putDouble(c('Grn '),co.green);d.putDouble(c('Bl  '),co.blue);return d;}
function run(key,d){executeAction(s(key),d||new ActionDescriptor(),DialogModes.NO);}
function setTarget(what,to,properties){var d=new ActionDescriptor(),r=new ActionReference();r.putEnumerated(s(what),s('ordinal'),s('targetEnum'));d.putReference(c('null'),r);d.putObject(c('T   '),s(to),properties);run('set',d);}
function maskRef(){var r=new ActionReference();r.putEnumerated(c('Chnl'),c('Chnl'),c('Msk '));return r;}
function loadMask(){var d=new ActionDescriptor(),r=new ActionReference();r.putProperty(c('Chnl'),c('fsel'));d.putReference(c('null'),r);d.putReference(c('T   '),maskRef());run('set',d);}
function makeMask(){var d=new ActionDescriptor();d.putClass(c('Nw  '),c('Chnl'));d.putReference(c('At  '),maskRef());d.putEnumerated(c('Usng'),c('UsrM'),c('RvlS'));run('make',d);}
function wrong(){throw Error('此操作当前不可用');}
var p=new ActionDescriptor(),z=new ActionDescriptor();
if(now.kind==='text'){
 var t=l.textItem;
 if(a==='fonts'){var fonts=[];for(var i=0;i<app.fonts.length;i++){var f=app.fonts[i];fonts.push([f.family,f.style,f.postScriptName]);}return {fonts:fonts};}
 if(a==='edit'){app.currentTool='typeCreateOrEditTool';}
 else if(now.mixed && a!=='align')throw Error('混合样式请在 PS 中局部修改');
 else if(a==='font')t.font=app.fonts.getByName(v).postScriptName;
 else if(a==='size')t.size=typeMeasure(0.1,1296);
 else if(a==='vertical')t.verticalScale=num(1,1000);
 else if(a==='tracking')t.tracking=num(-1000,10000,true);
 else if(a==='leading'){var lineHeight=typeMeasure(0.01,5000);t.useAutoLeading=false;t.leading=lineHeight;}
 else if(a==='reset'){t.useAutoLeading=true;t.tracking=0;}
 else if(a==='color')t.color=solid();
 else if(a==='align' && /^(left|right|center)$/.test(v)){if(v==='left')t.justification=Justification.LEFT;else if(v==='right')t.justification=Justification.RIGHT;else t.justification=Justification.CENTER;}
 else wrong();
}else if(now.kind==='selection'){
 if(a==='inverse')selection.invert();else if(a==='deselect')selection.deselect();else if(a==='mask')makeMask();
 else if(a==='feather')selection.feather(num(0.1,1000));else if(a==='grow')selection.expand(num(1,100,true));else if(a==='shrink')selection.contract(num(1,100,true));else if(a==='smooth')selection.smooth(num(1,100,true));
 else if(a==='fg'||a==='bg')selection.fill(a==='fg'?app.foregroundColor:app.backgroundColor);
 else if(a==='clear'){if(l.typename!=='ArtLayer'||l.kind!==LayerKind.NORMAL||l.isBackgroundLayer||l.pixelsLocked||l.allLocked||doc.activeChannels.length!==doc.componentChannels.length)throw Error('仅可移除解锁像素图层中的选区');selection.clear();}
 else if(a==='content'){p.putEnumerated(c('Usng'),c('FlCn'),s('contentAware'));run('fill',p);}
 else wrong();
}else if(now.kind==='pixel'){
 if(a==='subject'){p.putBoolean(s('sampleAllLayers'),false);run('autoCutout',p);}else if(a==='remove')run('removeBackground');
 else if(a==='place'){p.putPath(c('null'),new File(v));run('placeEvent',p);}
 else if(a==='hue'){var r=new ActionReference();r.putClass(s('adjustmentLayer'));p.putReference(c('null'),r);z.putObject(s('type'),s('hueSaturation'),new ActionDescriptor());p.putObject(s('using'),s('adjustmentLayer'),z);run('make',p);}
 else wrong();
}else if(now.kind==='mask'){
 if(a==='invertMask')run('invert');else if(a==='load')loadMask();else if(a==='density'||a==='feather'){
 if(a==='density')p.putUnitDouble(s('userMaskDensity'),s('percentUnit'),num(0,100));else p.putUnitDouble(s('userMaskFeather'),s('pixelsUnit'),num(0,1000));setTarget('layer','layer',p);
 }else wrong();
}else if(now.kind==='shape'){
 if(a==='copyLayer')l.duplicate();
 else if(a==='radius' && now.radius!==undefined){var radii=new ActionDescriptor(),corners=['topLeft','topRight','bottomLeft','bottomRight'];radii.putInteger(s('unitValueQuadVersion'),1);for(var k=0;k<4;k++)radii.putUnitDouble(s(corners[k]),s('pixelsUnit'),num(0,10000));p.putInteger(s('keyOriginType'),1);p.putObject(s('keyOriginRRectRadii'),s('radii'),radii);run('changePathDetails',p);}
 else if(a==='fill'){p.putObject(s('color'),s('RGBColor'),colorInfo());setTarget('contentLayer','solidColorLayer',p);}
 else if(a==='stroke'||a==='width'||a==='dash'||a==='noStroke'){
 z.putInteger(s('strokeStyleVersion'),2);z.putBoolean(s('strokeEnabled'),a!=='noStroke');
 if(a==='width')z.putUnitDouble(s('strokeStyleLineWidth'),s('pixelsUnit'),num(0,1000));
 if(a==='stroke'){var fill=new ActionDescriptor();fill.putObject(s('color'),s('RGBColor'),colorInfo());z.putObject(s('strokeStyleContent'),s('solidColorLayer'),fill);}
 if(a==='dash'){var dash=new ActionList();if(v==='dashed'){dash.putUnitDouble(s('noneUnit'),4);dash.putUnitDouble(s('noneUnit'),2);}z.putList(s('strokeStyleLineDashSet'),dash);}
 p.putObject(s('strokeStyle'),s('strokeStyle'),z);setTarget('contentLayer','shapeStyle',p);
 }else wrong();
}else if(now.kind==='crop' && a==='exitCrop'){app.currentTool='moveTool';}else wrong();
try{return read();}catch(e){return {flags:'00'};}
";
}
}
