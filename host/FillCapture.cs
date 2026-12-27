using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace PSAICanvas {
public sealed class CanvasClipboardSnapshot {
    public byte[] Png;
    public Dictionary<string,object> Info;
}
public static partial class FillCapture {
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    static object Run(string body) { try { return typeof(Photoshop).GetMethod("Run",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[] {body}); } catch(TargetInvocationException ex) { throw ex.InnerException ?? ex; } }
    static object RunSnapshot(string body) { try { return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[] {body}); } catch(TargetInvocationException ex) { throw ex.InnerException ?? ex; } }
    public static CanvasClipboardSnapshot CaptureClipboard(string folder) {
        Directory.CreateDirectory(folder);string image=Path.Combine(folder,"clipboard-"+Guid.NewGuid().ToString("N")+".png");
        string script=@"
if(!app.documents.length)throw new Error('请先在 Photoshop 打开需要复制的画面。');
var source=app.activeDocument,oldUnits=app.preferences.rulerUnits,oldDialogs=app.displayDialogs;
// Never silently change precision or color mode to fit a clipboard format.
if(source.bitsPerChannel==BitsPerChannelType.THIRTYTWO || (source.mode!=DocumentMode.RGB && source.mode!=DocumentMode.GRAYSCALE && source.mode!=DocumentMode.INDEXEDCOLOR && source.mode!=DocumentMode.BITMAP))throw new Error('当前画面为 32 位或不支持无损 PNG 的颜色模式，未降位或转换颜色。请使用 PS 原生复制。');
try {
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;
 var info={name:source.name,width:source.width.as('px'),height:source.height.as('px')};
 // Photoshop's Save a Copy exports the merged PNG directly. No temporary
 // document, selection/channel switch or bit-depth change. Protect the save
 // compositor too: a direct Save a Copy can temporarily invalidate the GPU.
 var png=new ActionDescriptor(),save=new ActionDescriptor();
 png.putEnumerated(stringIDToTypeID('PNGInterlaceType'),stringIDToTypeID('PNGInterlaceType'),stringIDToTypeID('PNGInterlaceNone'));
 png.putEnumerated(stringIDToTypeID('PNGFilter'),stringIDToTypeID('PNGFilter'),stringIDToTypeID('PNGFilterAdaptive'));
 png.putInteger(stringIDToTypeID('compression'),0);
 save.putObject(charIDToTypeID('As  '),charIDToTypeID('PNGF'),png);save.putPath(charIDToTypeID('In  '),new File(IMAGEPATH));
 save.putBoolean(charIDToTypeID('Cpy '),true);save.putBoolean(charIDToTypeID('LwCs'),true);save.putBoolean(stringIDToTypeID('embedProfiles'),true);
 executeAction(charIDToTypeID('save'),save,DialogModes.NO);
 return info;
}finally{
 app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;
}".Replace("IMAGEPATH",Json.Encode(image));
        try{
            var info=(Dictionary<string,object>)RunSnapshot(script);byte[] png=File.ReadAllBytes(image);
            if(png.Length<33 || System.Text.Encoding.ASCII.GetString(png,12,4)!="IHDR")throw new InvalidDataException("未读取到有效的无损 PNG。");
            info["bitDepth"]=(int)png[24];return new CanvasClipboardSnapshot{Info=info,Png=png};
        }
        finally{if(File.Exists(image))File.Delete(image);}
    }
    public static Dictionary<string,object> CaptureReference(string folder,int maximumEdge=4096,int targetDocument=0) {
        if(maximumEdge<1 || maximumEdge>4096)throw new ArgumentOutOfRangeException("maximumEdge");
        Directory.CreateDirectory(folder);
        string image=Path.Combine(folder,"reference-"+Guid.NewGuid().ToString("N")+".png");
        string script=@"
if(!app.documents.length)throw new Error('请先在 Photoshop 打开需要作为参考图的画面。');
var previousDocument=app.activeDocument;
if(TARGETDOC){var foundDocument=null;for(var di=0;di<app.documents.length;di++)if(app.documents[di].id===TARGETDOC)foundDocument=app.documents[di];if(!foundDocument)throw new Error('原文档已关闭。');app.activeDocument=foundDocument;}
var source=app.activeDocument,oldUnits=app.preferences.rulerUnits,oldDialogs=app.displayDialogs,copy=null;
try {
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;
 var info={docId:source.id,docName:source.name,docWidth:source.width.as('px'),docHeight:source.height.as('px'),name:source.name,width:source.width.as('px'),height:source.height.as('px'),source:'current'};
 copy=source.duplicate('RECAST Reference Snapshot',true);
 copy.activeChannels=copy.componentChannels;copy.selection.deselect();
 if(copy.mode!==DocumentMode.RGB)copy.changeMode(ChangeMode.RGB);
 copy.bitsPerChannel=BitsPerChannelType.EIGHT;
 copy.convertProfile('sRGB IEC61966-2.1',Intent.RELATIVECOLORIMETRIC,true,true);
 var w=copy.width.as('px'),h=copy.height.as('px'),scale=Math.min(1,MAXIMUMEDGE/Math.max(w,h));
 if(scale<1)copy.resizeImage(UnitValue(Math.max(1,Math.round(w*scale)),'px'),UnitValue(Math.max(1,Math.round(h*scale)),'px'),null,ResampleMethod.BICUBIC);
 info.width=copy.width.as('px');info.height=copy.height.as('px');
 var options=new PNGSaveOptions();options.compression=6;copy.saveAs(new File(IMAGEPATH),options,true,Extension.LOWERCASE);
 return info;
}finally{
 try{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);}finally{
  try{app.activeDocument=previousDocument;}finally{app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;}
 }
}".Replace("IMAGEPATH",Json.Encode(image)).Replace("MAXIMUMEDGE",maximumEdge.ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace("TARGETDOC",targetDocument.ToString());
        try {
            var info=(Dictionary<string,object>)RunSnapshot(script);
            string name=Json.Str(info,"name");info["name"]=name.Length>240?name.Substring(0,240):name;
            info["dataUrl"]=ApiClient.DataUrl(File.ReadAllBytes(image));
            return info;
        }finally{if(File.Exists(image))File.Delete(image);}
    }
    public static Dictionary<string,object> Capture(string folder,bool expand = false) {
        return CaptureCanvas(folder,expand,false,false);
    }
    public static Dictionary<string,object> CaptureForGeneration(string folder,string mode,string instruction) {
        if(mode!="auto" && mode!="fill" && mode!="expand" && mode!="material")throw new ArgumentException("未知生成方式。");
        return CaptureCanvas(folder,mode=="expand",mode=="auto" || mode=="material",true,mode=="material");
    }
    public static void ValidateCreationVersion(IDictionary<string,object> meta,int layerId,int[] sceneLayers){
        // This only validates IDs/visibility. It does not switch documents or
        // channels, so a screenshot shield would only hide the user's canvas.
        Run("var target="+Json.Encode(meta)+",layerId="+layerId+",owned="+Json.Encode(sceneLayers)+";\n"+@"
var doc=null;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===target.docId && app.documents[i].name===target.docName)doc=app.documents[i];
if(!doc)throw new Error('原文档已关闭或更名，未读取其它文档。');
if(Math.abs(doc.width.as('px')-target.docWidth)>.01 || Math.abs(doc.height.as('px')-target.docHeight)>.01)throw new Error('原文档画布尺寸已变化，未生成反馈。');
function find(p,id){for(var j=0;j<p.layers.length;j++){var l=p.layers[j];if(l.id===id)return l;if(l.typename==='LayerSet'){var c=find(l,id);if(c)return c;}}return null;}
function visible(l){if(!l)return false;while(l && l.typename!=='Document'){if(!l.visible)return false;l=l.parent;}return true;}
var chosen=find(doc,layerId);if(!chosen)throw new Error('该版本图层已删除，未生成反馈。');
if(!visible(chosen))throw new Error('该版本当前未显示，请明确切换到该版本后再读取反馈；本操作未改变图层。');
for(var n=0;n<owned.length;n++)if(owned[n]!==layerId && visible(find(doc,owned[n])))throw new Error('其它版本同时可见，无法把当前画面归属到单个版本；未改变图层。');
return true;");
    }
    public static void PresentCreationVersion(IDictionary<string,object> meta,int layerId,int[] sceneLayers){
        var target=new{docId=Convert.ToInt32(meta["docId"]),docName=Json.Str(meta,"docName"),docWidth=Convert.ToDouble(meta["docWidth"]),docHeight=Convert.ToDouble(meta["docHeight"])};
        RunSnapshot("var target="+Json.Encode(target)+",layerId="+layerId+",owned="+Json.Encode(sceneLayers)+";\n"+@"
var doc=null,previous=app.documents.length?app.activeDocument:null;
for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===target.docId && app.documents[i].name===target.docName){doc=app.documents[i];break;}
if(!doc)throw new Error('原文档已关闭或更名，未读取其他文档作为反馈。');
if(Math.abs(doc.width.as('px')-target.docWidth)>.01 || Math.abs(doc.height.as('px')-target.docHeight)>.01)throw new Error('原文档画布尺寸已变化，未切换回填版本。');
function find(parent,id){for(var j=0;j<parent.layers.length;j++){var l=parent.layers[j];if(l.id===id)return l;if(l.typename==='LayerSet'){var child=find(l,id);if(child)return child;}}return null;}
var chosen=find(doc,layerId);if(!chosen)throw new Error('该版本的回填图层已被删除，不能假报回填成功。生成结果仍保留。');
var parent=chosen.parent;while(parent && parent.typename==='LayerSet'){if(!parent.visible)throw new Error('该版本所在图层组被隐藏，请先显示该组再查看反馈。');parent=parent.parent;}
var oldLayer=doc.activeLayer,changes=[];
try{
 app.activeDocument=doc;
 for(var n=0;n<owned.length;n++){var sibling=find(doc,owned[n]);if(sibling && sibling.id!==layerId){changes.push({layer:sibling,visible:sibling.visible});sibling.visible=false;}}
 changes.push({layer:chosen,visible:chosen.visible});chosen.visible=true;return true;
}catch(error){for(var r=changes.length-1;r>=0;r--){try{changes[r].layer.visible=changes[r].visible;}catch(ignore){}}throw error;
}finally{try{doc.activeLayer=oldLayer;}finally{if(previous)app.activeDocument=previous;}}
");
    }
    public static Dictionary<string,object> CaptureCreation(string folder,string kind) {
        if(kind!="current" && kind!="selection" && kind!="layer")throw new ArgumentException("请选择当前画面、选区或选中图层。");
        return CaptureCanvas(folder,false,true,false,false,kind);
    }
    public static Dictionary<string,object> CaptureStudio(string folder) {
        Directory.CreateDirectory(folder);
        return CaptureCanvas(folder,false,true,false,false,"studio");
    }
    static Dictionary<string,object> CaptureCanvas(string folder,bool expand,bool automatic,bool releaseSelection,bool material=false,string creationKind="") {
        Directory.CreateDirectory(folder);
        string image=Path.Combine(folder,Guid.NewGuid().ToString("N")+".png");
        string preview=image+".preview.png";
        string mask=Path.Combine(folder,Guid.NewGuid().ToString("N")+"-selection");
        string script=@"
if(!app.documents.length)throw new Error('请先在 Photoshop 打开需要编辑的画面。');
var source=app.activeDocument,oldUnits=app.preferences.rulerUnits,oldDialogs=app.displayDialogs,copy=null,stage='读取选区',cropToolReleased=false;
try {
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;
 // Enter commits crop geometry but leaves the crop tool active. Restoring the
 // source after a snapshot then reopens its crop frame. Generation deliberately
 // returns to an editing tool; ordinary/reference captures retain their tool.
 if(RELEASESELECTION && app.currentTool==='cropTool') {
  stage='退出裁剪工具';app.currentTool='moveTool';cropToolReleased=true;
 }
 stage='读取选区';
 if(typeof BitsPerChannelType!=='undefined' && BitsPerChannelType.THIRTYTWO && source.bitsPerChannel===BitsPerChannelType.THIRTYTWO)throw new Error('当前画面为 32 位 HDR 模式，请先在 Photoshop「图像 → 模式」转为 16 位或 8 位后再生成。');
 var sourceBitDepth=(typeof BitsPerChannelType!=='undefined' && BitsPerChannelType.SIXTEEN && source.bitsPerChannel===BitsPerChannelType.SIXTEEN)?16:8;
 var sourceColorMode=String(source.mode||'').replace(/^DocumentMode\./,'');
 var sourceColorProfile='';try{sourceColorProfile=String(source.colorProfileName||'');}catch(ignoreSrcProfile){sourceColorProfile='untagged';}
 var selected=null;try{selected=source.selection.bounds;}catch(noSelection){}
 if(CREATIONKIND==='selection' && !selected)throw new Error('当前没有选区，请先框选，或引用当前画面。');
 if(CREATIONKIND==='current' || CREATIONKIND==='layer' || CREATIONKIND==='studio')selected=null;
 var expanding=EXPAND;
 if(!selected && !expanding && !AUTOMATIC)throw new Error('请先建立选区，或使用“自动识别”调整整张画面。');
 var docWidth=source.width.as('px'),docHeight=source.height.as('px');
 var s=selected?[selected[0].as('px'),selected[1].as('px'),selected[2].as('px'),selected[3].as('px')]:[0,0,docWidth,docHeight];
 // Adaptive Smart Crop-to-Context: give small/medium local selections generous
 // surrounding lighting & perspective context (128..512px) and ensure a minimum
 // 512px frame when document allows so the model never guesses in a tiny tunnel.
 var selW=s[2]-s[0],selH=s[3]-s[1],selMax=Math.max(selW,selH);
 var desiredPad=selMax<=1000?Math.round(selMax*0.5):Math.round(selMax*0.35);
 var padding=Math.max(128,Math.min(512,desiredPad));
 var b=[Math.max(0,Math.floor(s[0]-padding)),Math.max(0,Math.floor(s[1]-padding)),Math.min(docWidth,Math.ceil(s[2]+padding)),Math.min(docHeight,Math.ceil(s[3]+padding))];
 if(selected && !expanding){
  var minFrame=512;
  if(b[2]-b[0]<minFrame && docWidth>b[2]-b[0]){var needW=Math.min(docWidth,minFrame)-(b[2]-b[0]);var addL=Math.floor(needW/2);b[0]=Math.max(0,b[0]-addL);b[2]=Math.min(docWidth,b[0]+Math.min(docWidth,minFrame));b[0]=Math.max(0,b[2]-Math.min(docWidth,minFrame));}
  if(b[3]-b[1]<minFrame && docHeight>b[3]-b[1]){var needH=Math.min(docHeight,minFrame)-(b[3]-b[1]);var addT=Math.floor(needH/2);b[1]=Math.max(0,b[1]-addT);b[3]=Math.min(docHeight,b[1]+Math.min(docHeight,minFrame));b[1]=Math.max(0,b[3]-Math.min(docHeight,minFrame));}
 }
 if(expanding)b=[0,0,docWidth,docHeight];
 if(b[2]-b[0]>32767 || b[3]-b[1]>32767 || (b[2]-b[0])*(b[3]-b[1])>64000000)throw new Error('处理范围超过单边 32767 或 6400 万像素，请建立较小选区后使用选区修改。');
 var meta={docId:source.id,docName:source.name,sourceLayerId:source.activeLayer.id,docWidth:docWidth,docHeight:docHeight,bounds:b,selection:!!selected,fill:true,expand:expanding,autoExpand:expanding && !selected,global:false,pixelWidth:b[2]-b[0],pixelHeight:b[3]-b[1],cropToolReleased:cropToolReleased,sourceColorMode:sourceColorMode,sourceBitDepth:sourceBitDepth,sourceColorProfile:sourceColorProfile};
 var parents=[],ancestor=source.activeLayer.parent;
 while(ancestor && ancestor.typename==='LayerSet'){parents.push(ancestor.id);ancestor=ancestor.parent;}
 meta.sourceParents=parents.join('/');
 meta.sourceLayerName=source.activeLayer.name;
 // Display only. Never resolve or authorize a write by these names.
 for(var j=0;j<parents.length;j++)try{
  var ar=new ActionReference(),ak=stringIDToTypeID('artboardEnabled');ar.putProperty(stringIDToTypeID('property'),ak);ar.putIdentifier(stringIDToTypeID('layer'),parents[j]);
  var ad=executeActionGet(ar);if(ad.hasKey(ak)&&ad.getBoolean(ak)){var ap=source.activeLayer.parent;for(var aj=0;aj<j;aj++)ap=ap.parent;meta.sourceBoardName=ap.name;break;}
 }catch(noBoardLabel){}
 meta.sourceDpi=Number(source.resolution)||0;meta.sourceDepthKey=String(source.bitsPerChannel||'');
 if((RELEASESELECTION || CREATIONKIND==='selection') && selected){var historyRef=new ActionReference();historyRef.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));meta.captureHistoryId=executeActionGet(historyRef).getInteger(stringIDToTypeID('ID'));meta.selectionReleaseState='pending';}
 if(CREATIONKIND==='studio'){
  var studioHistory=new ActionReference();studioHistory.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
  meta.captureHistoryId=executeActionGet(studioHistory).getInteger(stringIDToTypeID('ID'));
 }
 stage='创建图像副本';
 var layerPath=[];
 if(CREATIONKIND==='layer'){
  var layerCursor=source.activeLayer;
  while(layerCursor && layerCursor!==source){var parentLayer=layerCursor.parent;for(var li=0;li<parentLayer.layers.length;li++)if(parentLayer.layers[li]===layerCursor){layerPath.unshift(li);break;}layerCursor=parentLayer;}
 }
 copy=source.duplicate('RECAST Snapshot',CREATIONKIND!=='layer');
 if(CREATIONKIND==='layer'){var ownerLayer=copy;for(var lp=0;lp<layerPath.length;lp++){var chosenLayer=ownerLayer.layers[layerPath[lp]];for(var lj=0;lj<ownerLayer.layers.length;lj++)ownerLayer.layers[lj].visible=lj===layerPath[lp];chosenLayer.visible=true;ownerLayer=chosenLayer;}meta.referenceKind='layer';}

 // The same merged duplicate can supply a small full-document preview after
 // the edit pixels/mask have been exported. Never capture from panel polling.
 var previewHistory=null;if(RELEASESELECTION || CREATIONKIND)try{previewHistory=copy.activeHistoryState;}catch(noPreviewHistory){}
 var selectionName=SELECTIONNAME,selection=null;
 if(!selected && AUTOMATIC){
  // A transparent hole or a soft corner is not a canvas extension. Use
  // the merged layer's pixel bounds, before creating any alpha channels.
  var ink=copy.activeLayer.bounds;
  var hasPixels=ink[2].as('px')>ink[0].as('px') && ink[3].as('px')>ink[1].as('px');
  var hasBlankStrip=hasPixels && (ink[0].as('px')>=1 || ink[1].as('px')>=1 || ink[2].as('px')<=docWidth-1 || ink[3].as('px')<=docHeight-1);
  meta.global=!!CREATIONKIND || MATERIAL || !hasBlankStrip;
 }
 if(!meta.global){
  stage='创建选区通道';selection=copy.channels.add();selection.name=selectionName;
  // Photoshop does not copy the active selection when duplicating a document.
  // Store it from the original into the duplicate's alpha channel, leaving the
  // original document's channels, pixels and selection intact.
  stage='保存选区';
  if(selected){app.activeDocument=source;source.selection.store(selection,SelectionType.REPLACE);app.activeDocument=copy;}
  else {
   stage='识别扩展空白';copy.activeChannels=copy.componentChannels;
   try {
    var td=new ActionDescriptor(),tr=new ActionReference(),transparent=new ActionReference();
    tr.putProperty(charIDToTypeID('Chnl'),charIDToTypeID('fsel'));td.putReference(charIDToTypeID('null'),tr);
    transparent.putEnumerated(charIDToTypeID('Chnl'),charIDToTypeID('Chnl'),charIDToTypeID('Trsp'));td.putReference(charIDToTypeID('T   '),transparent);
    executeAction(charIDToTypeID('setd'),td,DialogModes.NO);
    var visible=copy.selection.bounds;
    copy.selection.invert();var blank=copy.selection.bounds;
   }catch(noBlank){
    if(!AUTOMATIC)throw new Error('未找到可自动补全的透明空白。若扩展区域是白色，请先框选需要补全的空白，再点生成。');
    meta.global=true;
   }
   meta.expand=!meta.global;meta.autoExpand=!meta.global;
   if(!meta.global)copy.selection.store(selection,SelectionType.REPLACE);
  }
 }
 stage='切换图像通道';copy.activeChannels=copy.componentChannels;
 stage='裁剪上下文';
 if(b[0] || b[1] || b[2]<docWidth || b[3]<docHeight)copy.crop([UnitValue(b[0],'px'),UnitValue(b[1],'px'),UnitValue(b[2],'px'),UnitValue(b[3],'px')]);
 stage='转换图像颜色';
 if(typeof DocumentMode!=='undefined' && DocumentMode.BITMAP && copy.mode===DocumentMode.BITMAP)copy.changeMode(ChangeMode.GRAYSCALE);
 if(copy.mode!==DocumentMode.RGB)copy.changeMode(ChangeMode.RGB);
 if(copy.bitsPerChannel!==BitsPerChannelType.EIGHT)copy.bitsPerChannel=BitsPerChannelType.EIGHT;
 try{copy.convertProfile('sRGB IEC61966-2.1',Intent.RELATIVECOLORIMETRIC,true,true);}catch(ignoreProfile){try{copy.colorProfileName='sRGB IEC61966-2.1';}catch(ignoreAssign){}}
 stage='恢复 RGB 通道';copy.activeChannels=[copy.channels[0],copy.channels[1],copy.channels[2]];
 copy.selection.deselect();
 stage='导出图像';var options=new PNGSaveOptions();options.compression=4;copy.saveAs(new File(IMAGEPATH),options,true,Extension.LOWERCASE);
 if(meta.global)return meta;
 stage='导出选区数据';
 // Keep only our alpha channel, then export its pixel values without painting a
 // mask layer. The host reads that channel and creates the PNG outside Photoshop.
 for(var i=copy.channels.length-1;i>=0;i--)if(copy.channels[i].kind!==ChannelType.COMPONENT && copy.channels[i].name!==selectionName)copy.channels[i].remove();
 meta.selectionPsb=Math.max(meta.pixelWidth,meta.pixelHeight)>30000;
 var psd=meta.selectionPsb?new LargeDocumentFormatSaveOptions():new PhotoshopSaveOptions();psd.alphaChannels=true;psd.layers=false;psd.embedColorProfile=false;psd.spotColors=false;
 copy.saveAs(new File(MASKPATH+(meta.selectionPsb?'.psb':'.psd')),psd,true,Extension.LOWERCASE);
 if(previewHistory && (b[0]>0 || b[1]>0 || b[2]<docWidth || b[3]<docHeight)) {
  // Very low history limits may retire this state. Preview failure must not
  // discard successfully captured edit pixels; the host then uses context.
  try {
   copy.activeHistoryState=previewHistory;
   if(!(Math.abs(copy.width.as('px')-docWidth)<=0.01 && Math.abs(copy.height.as('px')-docHeight)<=0.01))throw new Error('Preview geometry changed');
   copy.activeChannels=copy.componentChannels;copy.selection.deselect();
   if(copy.mode!==DocumentMode.RGB)copy.changeMode(ChangeMode.RGB);copy.bitsPerChannel=BitsPerChannelType.EIGHT;
   try{copy.convertProfile('sRGB IEC61966-2.1',Intent.RELATIVECOLORIMETRIC,true,true);}catch(ignorePreviewProfile){}
   var previewScale=Math.min(1,1280/Math.max(docWidth,docHeight));
   if(previewScale<1)copy.resizeImage(UnitValue(Math.max(1,Math.round(docWidth*previewScale)),'px'),UnitValue(Math.max(1,Math.round(docHeight*previewScale)),'px'),null,ResampleMethod.BICUBIC);
   copy.saveAs(new File(PREVIEWPATH),options,true,Extension.LOWERCASE);
   meta.previewBounds=[0,0,docWidth,docHeight];
  }catch(previewError){}
 }
 return meta;
}catch(captureError){throw new Error(stage+'：'+captureError.message);}
// Closing the duplicate restores normal painting. An explicit app.refresh()
// here can erase Photoshop's COM return value after a successful export.
finally{try{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);}finally{app.activeDocument=source;app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;}}
".Replace("IMAGEPATH",Json.Encode(image)).Replace("PREVIEWPATH",Json.Encode(preview)).Replace("MASKPATH",Json.Encode(mask)).Replace("SELECTIONNAME",Json.Encode("RECAST Selection "+Guid.NewGuid().ToString("N"))).Replace("EXPAND",expand?"true":"false").Replace("AUTOMATIC",automatic?"true":"false").Replace("RELEASESELECTION",releaseSelection?"true":"false").Replace("MATERIAL",material?"true":"false").Replace("CREATIONKIND",Json.Encode(creationKind));
        try {
            // RunSnapshot owns the shield for the Photoshop transaction. The
            // duplicate is already closed and the source restored on return;
            // PSD decoding/PNG encoding below must not retain another lease.
            var meta=(Dictionary<string,object>)RunSnapshot(script);
            // Studio consumes only the full image. Avoid allocating an empty full-size mask.
            if(creationKind=="studio")return new Dictionary<string,object>{{"meta",meta},{"image",ApiClient.DataUrl(File.ReadAllBytes(image))}};
            double overlap=Json.Bool(meta,"autoExpand")?.1:0;
            string selectionMask;
            if(Json.Bool(meta,"global")){
                using(var editable=new System.Drawing.Bitmap(Convert.ToInt32(meta["pixelWidth"]),Convert.ToInt32(meta["pixelHeight"])))
                using(var output=new MemoryStream()){
                    editable.Save(output,System.Drawing.Imaging.ImageFormat.Png);
                    selectionMask=ApiClient.DataUrl(output.ToArray());
                }
            }else selectionMask=PsdSelectionMask.Read(mask+(Json.Bool(meta,"selectionPsb")?".psb":".psd"),overlap);
            meta.Remove("selectionPsb");
            if(overlap>0)meta["outpaintOverlap"]=overlap;
            string pixels=ApiClient.DataUrl(File.ReadAllBytes(image));
            string fullPreview=meta.ContainsKey("previewBounds") && File.Exists(preview)?ApiClient.DataUrl(File.ReadAllBytes(preview)):"";
            if(releaseSelection && meta.ContainsKey("captureHistoryId")) {
                // Both pixel and mask reads must succeed first. A later user edit or
                // selection changes the history state; never clear that new selection.
                SelectionRelease.TryOnce(meta,()=>ReleaseCapturedSelection(meta));
                // Keep the proof and outcome for a short, guarded release-only
                // retry by the caller. A valid snapshot is never recaptured.
            }
            return new Dictionary<string,object> { {"meta",meta},{"image",pixels},{"mask",selectionMask},{"preview",fullPreview} };
        } finally { if(File.Exists(image))File.Delete(image);if(File.Exists(preview))File.Delete(preview);foreach(string extension in new[]{".psd",".psb"})if(File.Exists(mask+extension))File.Delete(mask+extension); }
    }
    static string ReleaseCapturedSelection(IDictionary<string,object> meta) {
        // An in-progress selection gesture may not have committed a new history
        // state yet. Leave it alone rather than clearing it under the pointer.
        foreach(int key in new[]{1,2,4,16,17,18,32})if(GetAsyncKeyState(key)<0)return "input-held";
        string identity=meta.ContainsKey("docName")?" || app.activeDocument.name!=="+Json.Encode(Convert.ToString(meta["docName"])):"";
        // Deselecting the verified visible selection is the intended visible
        // edit, not a temporary-document transaction. Keep all stale-snapshot
        // guards, but do not create/reacquire a screenshot overlay for it.
        return Convert.ToString(Run("if(!app.documents.length || app.activeDocument.id!=="+Convert.ToInt32(meta["docId"])+identity+")return 'changed-document';var r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));if(executeActionGet(r).getInteger(stringIDToTypeID('ID'))!=="+Convert.ToInt32(meta["captureHistoryId"])+")return 'changed-history';try{app.activeDocument.selection.bounds;}catch(noSelection){return 'no-selection';}app.activeDocument.selection.deselect();return 'released';"));
    }
    public static System.Threading.Tasks.Task<string> CompleteSelectionRelease(IDictionary<string,object> meta,Func<string> currentSession,System.Threading.CancellationToken token) {
        return SelectionRelease.Complete(meta,currentSession,()=>ReleaseCapturedSelection(meta),token);
    }
    public static bool OriginalIsActive(IDictionary<string,object> meta) {
        return Convert.ToBoolean(Run("return app.documents.length && app.activeDocument.id==="+Convert.ToInt32(meta["docId"])+" && app.activeDocument.name==="+Json.Encode(Convert.ToString(meta["docName"]))+";"));
    }
    public static Dictionary<string,object> ActiveDocumentInfo() {
        return (Dictionary<string,object>)Run("if(!app.documents.length)return null;var d=app.activeDocument;return {docId:d.id,docName:d.name,docWidth:d.width.as('px'),docHeight:d.height.as('px')};");
    }
    public static Dictionary<string,object> ActiveLayerInfo() {
        return (Dictionary<string,object>)Run(@"if(!app.documents.length)return null;var d=app.activeDocument,l=d.activeLayer,r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),l.id);var q=executeActionGet(r),file='',comp=-1;try{file=q.getObjectValue(stringIDToTypeID('smartObject')).getString(stringIDToTypeID('fileReference'));comp=q.getObjectValue(stringIDToTypeID('smartObjectMore')).getInteger(stringIDToTypeID('comp'));}catch(noFile){}var count=1;try{var dr=new ActionReference();dr.putProperty(charIDToTypeID('Prpr'),stringIDToTypeID('targetLayersIDs'));dr.putEnumerated(charIDToTypeID('Dcmn'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));count=executeActionGet(dr).getList(stringIDToTypeID('targetLayersIDs')).count;}catch(noCount){}var chain=[],p=l.parent;while(p && p.typename==='LayerSet'){chain.push(p.id);p=p.parent;}var hr=new ActionReference();hr.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));var version=executeActionGet(hr).getInteger(stringIDToTypeID('ID'));return {parentPath:chain.join('/'),historyId:version,docId:d.id,docName:d.name,docWidth:d.width.as('px'),docHeight:d.height.as('px'),layerId:l.id,layerName:l.name,fileReference:file,selectedCount:count,compID:comp};");
    }
    public static Dictionary<string,object>[] DocumentsInfo() {
        var response=(Dictionary<string,object>)Run("var documents=[],active=app.documents.length?app.activeDocument.id:0;for(var i=0;i<app.documents.length;i++){var d=app.documents[i];documents.push({docId:d.id,docName:d.name,docWidth:d.width.as('px'),docHeight:d.height.as('px'),active:d.id===active});}return {documents:documents};");
        var result=new List<Dictionary<string,object>>();foreach(object item in Json.Array(response,"documents"))result.Add((Dictionary<string,object>)item);return result.ToArray();
    }
    public static bool GeometryMatches(IDictionary<string,object> meta) {
        if(!meta.ContainsKey("docWidth") || !meta.ContainsKey("docHeight"))return true;
        return Convert.ToBoolean(Run("return app.documents.length && Math.abs(app.activeDocument.width.as('px')-"+Convert.ToInt32(meta["docWidth"])+")<=0.01 && Math.abs(app.activeDocument.height.as('px')-"+Convert.ToInt32(meta["docHeight"])+")<=0.01;"));
    }
    public static int Place(string path, IDictionary<string,object> meta,bool background=false, Dictionary<string,object> displayProof=null,string linkSession=null) {
        // Use the smart object's full transform, including transparent pixels. Visible layer
        // bounds would incorrectly enlarge an irregular masked patch to the context rectangle.
        // Declare once, before both script fragments. Never replace tokens inside
        // a document title or path after serializing the caller's values.
        string layerMaskPath=VariantPreview.RequireMask(path,meta);
        string script="var META="+Json.Encode(meta)+",IMAGEPATH="+Json.Encode(path)+",LAYERMASKPATH="+Json.Encode(layerMaskPath)+
            ",BACKGROUND="+Json.Encode(background)+",preview="+Json.Encode(displayProof)+";"+@"
var previous=app.documents.length?app.activeDocument:null,doc=null;
for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===META.docId && app.documents[i].name===META.docName){doc=app.documents[i];break;}
if(!doc)throw new Error('原文档已关闭或更名，结果仍保存在本机。');
if(!BACKGROUND && doc!==previous)throw new Error('请先切回生成时的原文档。');
if(typeof META.docWidth!=='undefined' && !(Math.abs(doc.width.as('px')-META.docWidth)<=0.01 && Math.abs(doc.height.as('px')-META.docHeight)<=0.01))throw new Error('生成期间画布尺寸发生变化，请恢复尺寸后载入，或按新画布重新生成。');
var oldLayer=doc.activeLayer,oldChannels=doc.activeChannels,oldUnits=app.preferences.rulerUnits,oldDialogs=app.displayDialogs,selectionChannel=null,selectionStored=false,layer=null,before=null,complete=false,txError=null;
"+BatchLayer.PreviewValidation+BatchLayer.TargetGuard+LinkPhotoshopTargetProbe+@"
function findAnchor(parent,id){
 try{if(parent===doc && doc.activeLayer && doc.activeLayer.id===id)return doc.activeLayer;}catch(noActive){}
 for(var i=0;i<parent.layers.length;i++){var candidate=parent.layers[i];if(candidate.id===id)return candidate;if(candidate.typename==='LayerSet'){var nested=findAnchor(candidate,id);if(nested)return nested;}}
 return null;
}
function transform(){var ref=new ActionReference();ref.putEnumerated(charIDToTypeID('Lyr '),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));return executeActionGet(ref).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform'));}
function pixelSnap(value){
 var key=stringIDToTypeID('toolsPreferences'),snap=stringIDToTypeID('transformsSnapToPixels'),ref=new ActionReference();ref.putProperty(charIDToTypeID('Prpr'),key);ref.putEnumerated(charIDToTypeID('capp'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
 if(!arguments.length)return executeActionGet(ref).getObjectValue(key).getBoolean(snap);
 var p=new ActionDescriptor(),settings=new ActionDescriptor();p.putReference(charIDToTypeID('null'),ref);settings.putBoolean(snap,value);p.putObject(charIDToTypeID('T   '),key,settings);executeAction(charIDToTypeID('setd'),p,DialogModes.NO);
}
try{
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;if(app.activeDocument!==doc)app.activeDocument=doc;
 validatePreview();
 var anchor=requireAnchor(doc,META,findAnchor);
 if(META.linkInsert){
  if(linkSelectedLayerCount()!==1||doc.activeLayer.id!==anchor.id||anchor.typename!=='ArtLayer')throw Error('LINK_TARGET: 当前图层已变化，未插入。');
  if(linkHistoryId()!==META.captureHistoryId)throw Error('LINK_TARGET: 文档已修改，请重新接收。');
  var box=null;try{box=doc.selection.bounds;}catch(noSelection){}
  if(!!box!==(META.boundsSource==='selection'))throw Error('LINK_TARGET: 选区已变化，未插入。');
  if(box)for(var k=0;k<4;k++)if(Math.abs(box[k].as('px')-META.bounds[k])>.01)throw Error('LINK_TARGET: 选区已变化，未插入。');
 }
 function applySingle(){
  try{
   var selected=false;try{doc.selection.bounds;selected=true;}catch(noSelection){}
   // Store the exact selection in a private alpha channel in the target. No
   // full-canvas grayscale document, conversion or document switch is needed.
   if(selected){selectionChannel=doc.channels.add();selectionChannel.name='RECAST Temporary Selection';doc.selection.store(selectionChannel,SelectionType.REPLACE);selectionStored=true;doc.activeChannels=oldChannels;}
   // Place can replace the active empty layer. Give it a plugin-owned empty
   // layer so a user's later active layer is never consumed by placement.
   var holder=doc.artLayers.add(),holderId=holder.id;
   try{var d=new ActionDescriptor();d.putPath(charIDToTypeID('null'),new File(IMAGEPATH));executeAction(charIDToTypeID('Plc '),d,DialogModes.NO);if(doc.activeLayer.id!==holderId)try{holder.remove();}catch(ignoreEmptyHolder){}}
   catch(placeError){try{holder.remove();}catch(ignoreHolder){}throw placeError;}
   layer=doc.activeLayer;layer.name=META.linkInsert?'DesignFlow Link · 插入图片':META.variantCount>1?'DesignFlow Link · 方案 '+META.variant+'/'+META.variantCount:'DesignFlow Link · 生成结果';
   layer.move(anchor,ElementPlacement.PLACEBEFORE);
   var b=META.placementBounds || META.bounds,t=transform(),w=Math.sqrt(Math.pow(t.getDouble(2)-t.getDouble(0),2)+Math.pow(t.getDouble(3)-t.getDouble(1),2)),h=Math.sqrt(Math.pow(t.getDouble(6)-t.getDouble(0),2)+Math.pow(t.getDouble(7)-t.getDouble(1),2));
   var oldSnap=pixelSnap();
   try{
    if(oldSnap)pixelSnap(false);
    if(w!==b[2]-b[0] || h!==b[3]-b[1])layer.resize((b[2]-b[0])/w*100,(b[3]-b[1])/h*100,AnchorPosition.MIDDLECENTER);
    t=transform();layer.translate(UnitValue((b[0]+b[2]-t.getDouble(0)-t.getDouble(4))/2,'px'),UnitValue((b[1]+b[3]-t.getDouble(1)-t.getDouble(5))/2,'px'));
    if(typeof LAYERMASKPATH!=='undefined' && LAYERMASKPATH){
     var mh=doc.artLayers.add(),mhId=mh.id,mLayer=null;
     try{
      var md=new ActionDescriptor();md.putPath(charIDToTypeID('null'),new File(LAYERMASKPATH));executeAction(charIDToTypeID('Plc '),md,DialogModes.NO);
      if(doc.activeLayer.id!==mhId)try{mh.remove();}catch(ignoreMh){}
      mLayer=doc.activeLayer;
      var mt=transform(),mw=Math.sqrt(Math.pow(mt.getDouble(2)-mt.getDouble(0),2)+Math.pow(mt.getDouble(3)-mt.getDouble(1),2)),mhPx=Math.sqrt(Math.pow(mt.getDouble(6)-mt.getDouble(0),2)+Math.pow(mt.getDouble(7)-mt.getDouble(1),2));
      if(mw!==b[2]-b[0] || mhPx!==b[3]-b[1])mLayer.resize((b[2]-b[0])/mw*100,(b[3]-b[1])/mhPx*100,AnchorPosition.MIDDLECENTER);
      mt=transform();mLayer.translate(UnitValue((b[0]+b[2]-mt.getDouble(0)-mt.getDouble(4))/2,'px'),UnitValue((b[1]+b[3]-mt.getDouble(1)-mt.getDouble(5))/2,'px'));
      var td=new ActionDescriptor(),tr=new ActionReference(),trsp=new ActionReference();
      tr.putProperty(charIDToTypeID('Chnl'),charIDToTypeID('fsel'));td.putReference(charIDToTypeID('null'),tr);
      trsp.putEnumerated(charIDToTypeID('Chnl'),charIDToTypeID('Chnl'),charIDToTypeID('Trsp'));td.putReference(charIDToTypeID('T   '),trsp);
      executeAction(charIDToTypeID('setd'),td,DialogModes.NO);
      mLayer.remove();mLayer=null;
      doc.activeLayer=layer;
      var mk=new ActionDescriptor(),atRef=new ActionReference();
      mk.putClass(charIDToTypeID('Nw  '),charIDToTypeID('Chnl'));
      atRef.putEnumerated(charIDToTypeID('Chnl'),charIDToTypeID('Chnl'),charIDToTypeID('Msk '));
      mk.putReference(charIDToTypeID('At  '),atRef);
      mk.putEnumerated(charIDToTypeID('Usng'),charIDToTypeID('UsrM'),charIDToTypeID('RvlS'));
      executeAction(charIDToTypeID('Mk  '),mk,DialogModes.NO);
      doc.selection.deselect();
     }finally{if(mLayer)try{mLayer.remove();}catch(ignoreRmM){}else try{mh.remove();}catch(ignoreRmH){}}
    }
   }finally{if(oldSnap)pixelSnap(oldSnap);}
   if(META.variantCount>1)layer.visible=META.variant===1;
   if(META.linkInsert && parentPath(layer)!==META.sourceParents)throw Error('LINK_TARGET: 插入位置偏离目标画板，已回退。');
   if(previewLayer)previewLayer.remove();
   if(selectionStored){doc.selection.load(selectionChannel,SelectionType.REPLACE);selectionStored=false;}
   doc.activeChannels=oldChannels;
   if(selectionChannel){selectionChannel.remove();selectionChannel=null;}
   complete=true;
  }catch(err){txError=err;throw err;}
  finally{
   try{if(selectionStored)doc.selection.load(selectionChannel,SelectionType.REPLACE);}catch(ignoreSelection){}
   try{doc.activeChannels=oldChannels;}catch(ignoreActiveChannels){}
   try{if(selectionChannel)selectionChannel.remove();selectionChannel=null;}catch(ignoreSelectionChannel){}
  }
 }
 before=doc.activeHistoryState;
 var historyLabel=META.linkInsert?'DesignFlow Link · 插入图片':META.variantCount>1?'DesignFlow Link · 方案 '+META.variant+'/'+META.variantCount:'DesignFlow Link · 生成结果';
 try{
  doc.suspendHistory(historyLabel,'applySingle()');
  if(txError)throw txError;
  if(!complete || !layer)throw new Error('单张回填未完成，已回退。');
 }catch(error){
  try{doc.activeHistoryState=before;}catch(ignoreRollback){if(layer)try{layer.remove();}catch(ignoreRemove){}}
  throw error;
 }
}finally{
 try{if(app.activeDocument!==doc)app.activeDocument=doc;doc.activeLayer=oldLayer;doc.activeChannels=oldChannels;}catch(ignoreLayer){}
 try{if(previous && app.activeDocument!==previous)app.activeDocument=previous;}catch(ignorePrevious){}
 app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;
}
return layer.id;";
        return Photoshop.PlacementId(Json.Bool(meta,"linkInsert")?Photoshop.RunLinkScript(script,true,linkSession):RunSnapshot(script));
    }
    public static Dictionary<string,object> SelectVariant(IDictionary<string,object> meta,Dictionary<string,object>[] variants,string resultId) {
        string script="var meta="+Json.Encode(meta)+",entries="+Json.Encode(variants)+",targetId="+Json.Encode(resultId)+";\n"+@"
if(!app.documents.length || app.activeDocument.id!==meta.docId || app.activeDocument.name!==meta.docName)throw new Error('请先切回生成这些方案的原文档，再选择缩略图。');
var doc=app.activeDocument,oldLayer=doc.activeLayer,all=[],resolved=[],target=null,parents=[],changed=[];
function collect(parent){for(var i=0;i<parent.layers.length;i++){var layer=parent.layers[i];all.push(layer);if(layer.typename==='LayerSet')collect(layer);}}
function sourceFile(layer){try{if(layer.typename!=='ArtLayer' || layer.kind!==LayerKind.SMARTOBJECT)return '';var ref=new ActionReference();ref.putIdentifier(charIDToTypeID('Lyr '),layer.id);return executeActionGet(ref).getObjectValue(stringIDToTypeID('smartObject')).getString(stringIDToTypeID('fileReference'));}catch(ignore){return '';}}
collect(doc);
for(var i=0;i<entries.length;i++){
 var entry=entries[i],found=null;
 for(var j=0;j<all.length;j++)if(entry.layerId && all[j].id===entry.layerId){found=all[j];break;}
 // Older releases did not save layer IDs. The embedded file reference is unique,
 // unlike the visible layer name, and does not require activating any layer.
 if(!found)for(var j=0;j<all.length;j++)if(sourceFile(all[j])===entry.file){found=all[j];break;}
 if(found){resolved.push({id:entry.id,layerId:found.id,layer:found});if(entry.id===targetId)target=found;}
}
if(!target)throw new Error('这个方案的图层已删除或被替换，无法切换；原始 PNG 仍在“结果”目录中。');
var parent=target.parent;while(parent && parent.typename==='LayerSet'){parents.push(parent);parent=parent.parent;}
function applyVisibility(){
 try{
  for(var i=0;i<resolved.length;i++){var layer=resolved[i].layer,wanted=resolved[i].id===targetId;if(layer.visible!==wanted){changed.push({layer:layer,visible:layer.visible});layer.visible=wanted;}}
  for(var i=0;i<parents.length;i++)if(!parents[i].visible){changed.push({layer:parents[i],visible:false});parents[i].visible=true;}
 }catch(error){for(var i=changed.length-1;i>=0;i--)try{changed[i].layer.visible=changed[i].visible;}catch(ignoreRollback){}throw error;}
}
try{doc.suspendHistory('RECAST · 切换方案','applyVisibility()');}finally{try{if(doc.activeLayer.id!==oldLayer.id)doc.activeLayer=oldLayer;}catch(ignoreLayer){}}
var ids={};for(var i=0;i<resolved.length;i++)ids[resolved[i].id]=resolved[i].layerId;return ids;";
        return (Dictionary<string,object>)Run(script);
    }
}
}
