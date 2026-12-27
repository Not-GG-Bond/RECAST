using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace PSAICanvas {
public static partial class FillCapture {
    // Keep the same capability checks when capturing and when committing.
    const string LinkPhotoshopTargetProbe=@"
function linkSelectedLayerCount(){
 var keys=['targetLayersIDs','targetLayers'];
 for(var i=0;i<keys.length;i++){
  try{
   var key=stringIDToTypeID(keys[i]),ref=new ActionReference();
   ref.putProperty(charIDToTypeID('Prpr'),key);
   ref.putEnumerated(charIDToTypeID('Dcmn'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
   var desc=executeActionGet(ref);
   if(desc.hasKey(key)){
    var count=desc.getList(key).count;
    if(typeof count==='number' && isFinite(count) && count>=0 && count%1===0)return count;
   }
  }catch(unsupportedProperty){}
 }
 throw Error('LINK_TARGET: Photoshop '+app.version+' 无法核验选中的图层，已停止插入。');
}
function linkHistoryId(){
 try{
  var ref=new ActionReference();
  ref.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
  var id=executeActionGet(ref).getInteger(stringIDToTypeID('ID'));
  if(typeof id==='number' && isFinite(id) && id>0 && id%1===0)return id;
 }catch(unsupportedHistory){}
 throw Error('LINK_TARGET: Photoshop '+app.version+' 无法核验文档的历史状态，已停止插入。');
}
";

    // Read-only snapshot of the active Photoshop layer and its insert bounds.
    // Selection bounds take priority, then owning artboard bounds, then full
    // document bounds only when no artboard owns the active layer.
    public static Dictionary<string,object> ReadInsertTarget(string expectedSession=null) {
        string script=LinkPhotoshopTargetProbe+@"
if(!app.documents.length)throw new Error('LINK_TARGET: 请先在 Photoshop 中打开目标文档。');
var source=app.activeDocument,oldUnits=app.preferences.rulerUnits,oldDialogs=app.displayDialogs;
try{
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;
 if(linkSelectedLayerCount()!==1)throw new Error('LINK_TARGET: 请只选中单个图层后再插入，暂不支持多选图层。');
 var active=source.activeLayer;
 if(!active || active.typename!=='ArtLayer')throw new Error('LINK_TARGET: 请选中单个图层（不能是图层组或画板）后再插入。');
 var parents=[],boardName='',boardRect=null,boardFound=false;
 var abEnabledKey=stringIDToTypeID('artboardEnabled'),abKey=stringIDToTypeID('artboard'),abRectKey=stringIDToTypeID('artboardRect');
 var ancestor=active.parent;
 while(ancestor && ancestor.typename==='LayerSet'){
  parents.push(ancestor.id);
  var ar=new ActionReference();ar.putIdentifier(charIDToTypeID('Lyr '),ancestor.id);
  var ad=executeActionGet(ar);
  if(ad.hasKey(abEnabledKey) && ad.getBoolean(abEnabledKey)){
   if(boardFound)throw new Error('LINK_TARGET: 检测到嵌套画板，无法确定唯一画板范围。');
   boardFound=true;
   boardName=String(ancestor.name||'');
   if(!ad.hasKey(abKey))throw new Error('LINK_TARGET: 画板信息缺失，未退化到整图。');
   var ab=ad.getObjectValue(abKey);
   if(!ab.hasKey(abRectKey))throw new Error('LINK_TARGET: 画板矩形缺失，未退化到整图。');
   var rc=ab.getObjectValue(abRectKey);
   var l=rc.getDouble(stringIDToTypeID('left')),t=rc.getDouble(stringIDToTypeID('top')),r=rc.getDouble(stringIDToTypeID('right')),bt=rc.getDouble(stringIDToTypeID('bottom'));
   if(!isFinite(l)||!isFinite(t)||!isFinite(r)||!isFinite(bt)||r-l<=0||bt-t<=0)throw new Error('LINK_TARGET: 画板矩形无效，未退化到整图。');
   boardRect=[l,t,r,bt];
  }
  ancestor=ancestor.parent;
 }
 var docWidth=source.width.as('px'),docHeight=source.height.as('px');
 if(!isFinite(docWidth)||!isFinite(docHeight)||docWidth<=0||docHeight<=0)throw new Error('LINK_TARGET: 文档尺寸无效。');
 var hasSelection=false,selBounds=null;
 try{
  var sb=source.selection.bounds;
  if(sb && sb.length===4){
   var sl=sb[0].as('px'),st=sb[1].as('px'),sr=sb[2].as('px'),sbt=sb[3].as('px');
   if(isFinite(sl)&&isFinite(st)&&isFinite(sr)&&isFinite(sbt)&&sr-sl>0&&sbt-st>0){hasSelection=true;selBounds=[sl,st,sr,sbt];}
  }
 }catch(noSel){}
 if(hasSelection && boardRect && (selBounds[0]<boardRect[0] || selBounds[1]<boardRect[1] || selBounds[2]>boardRect[2] || selBounds[3]>boardRect[3]))throw new Error('LINK_TARGET: 选区不在目标画板内，请先核对画板。');
 var bounds=hasSelection?selBounds:(boardRect?boardRect:[0,0,docWidth,docHeight]);
 var boundsSource=hasSelection?'selection':(boardRect?'artboard':'document');
 var captureHistoryId=linkHistoryId();
 var colorProfile='';try{colorProfile=String(source.colorProfileName||'');}catch(noProfile){colorProfile='untagged';}
 var colorMode=String(source.mode||'').replace(/^DocumentMode\./,'');
 return {
  docId:source.id,
  docName:String(source.name||''),
  sourceLayerId:active.id,
  sourceLayerName:String(active.name||''),
  sourceParents:parents.join('/'),
  sourceBoardName:boardName,
  docWidth:docWidth,
  docHeight:docHeight,
  sourceDpi:Number(source.resolution)||0,
  sourceDepthKey:String(source.bitsPerChannel||''),
  sourceColorMode:colorMode,
  sourceColorProfile:colorProfile,
  bounds:bounds,
  boundsSource:boundsSource,
  hasSelection:hasSelection,
  captureHistoryId:captureHistoryId
 };
}finally{
 app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;
}";
        var result=Photoshop.RunLinkScript(script,false,expectedSession) as Dictionary<string,object>;
        if(result==null)throw new InvalidDataException("LINK_TARGET: 未读取到有效的 Photoshop 目标快照。");
        ValidateInsertTargetSnapshot(result);
        return result;
    }

    public static int InsertImage(Dictionary<string,object> target,string png,string expectedSession=null) {
        if(target==null)throw new ArgumentNullException("target");
        int imageWidth,imageHeight;
        string fullPath=VerifyLocalPng(png,out imageWidth,out imageHeight);
        var meta=BuildInsertMeta(target,imageWidth,imageHeight);
        meta["linkInsert"]=true;
        return Place(fullPath,meta,false,null,expectedSession);
    }

    public static double[] FitCenteredBounds(double[] targetBounds,int imageWidth,int imageHeight) {
        if(targetBounds==null || targetBounds.Length!=4)throw new ArgumentException("目标矩形必须包含 4 个数值。","targetBounds");
        double left=targetBounds[0],top=targetBounds[1],right=targetBounds[2],bottom=targetBounds[3];
        if(double.IsNaN(left)||double.IsInfinity(left)||double.IsNaN(top)||double.IsInfinity(top)||
           double.IsNaN(right)||double.IsInfinity(right)||double.IsNaN(bottom)||double.IsInfinity(bottom))
            throw new ArgumentException("目标矩形包含非有限数值。","targetBounds");
        double targetWidth=right-left,targetHeight=bottom-top;
        if(targetWidth<=0 || targetHeight<=0)throw new ArgumentException("目标矩形宽高必须大于 0。","targetBounds");
        if(imageWidth<=0 || imageHeight<=0)throw new ArgumentOutOfRangeException("imageWidth","图片尺寸必须大于 0。");
        double scale=Math.Min(targetWidth/imageWidth,targetHeight/imageHeight);
        double fittedWidth=imageWidth*scale,fittedHeight=imageHeight*scale;
        double centerX=(left+right)/2.0,centerY=(top+bottom)/2.0;
        return new[]{
            centerX-fittedWidth/2.0,
            centerY-fittedHeight/2.0,
            centerX+fittedWidth/2.0,
            centerY+fittedHeight/2.0
        };
    }

    internal static double[] ValidateInsertTargetSnapshot(IDictionary<string,object> target) {
        if(target==null)throw new InvalidDataException("LINK_TARGET: 缺少目标快照。");
        int n;
        if(!int.TryParse(Json.Str(target,"docId"),out n) || n<=0)throw new InvalidDataException("LINK_TARGET: 目标快照缺少有效 docId。");
        if(string.IsNullOrWhiteSpace(Json.Str(target,"docName")))throw new InvalidDataException("LINK_TARGET: 目标快照缺少 docName。");
        if(!int.TryParse(Json.Str(target,"sourceLayerId"),out n) || n<=0)throw new InvalidDataException("LINK_TARGET: 目标快照缺少有效 sourceLayerId。");
        object parentsObj;
        if(!target.TryGetValue("sourceParents",out parentsObj) || !(parentsObj is string))
            throw new InvalidDataException("LINK_TARGET: 目标快照缺少 sourceParents。");
        if(!int.TryParse(Json.Str(target,"captureHistoryId"),out n) || n<=0)
            throw new InvalidDataException("LINK_TARGET: 目标快照缺少有效 captureHistoryId。");
        double dw=ReadPositiveDouble(target,"docWidth"),dh=ReadPositiveDouble(target,"docHeight");
        if(dw<=0 || dh<=0)throw new InvalidDataException("LINK_TARGET: 目标快照文档尺寸无效。");
        var rawBounds=Json.Array(target,"bounds");
        if(rawBounds.Length!=4)throw new InvalidDataException("LINK_TARGET: 目标快照缺少 4 元 bounds。");
        var bounds=new double[4];
        for(int i=0;i<4;i++){
            double v=Convert.ToDouble(rawBounds[i]);
            if(double.IsNaN(v) || double.IsInfinity(v))throw new InvalidDataException("LINK_TARGET: 目标快照 bounds 包含无效值。");
            bounds[i]=v;
        }
        if(bounds[2]-bounds[0]<=0 || bounds[3]-bounds[1]<=0)
            throw new InvalidDataException("LINK_TARGET: 目标快照 bounds 宽高无效。");
        return bounds;
    }

    internal static string VerifyLocalPng(string png,out int width,out int height) {
        if(string.IsNullOrWhiteSpace(png))throw new ArgumentException("PNG 路径不能为空。","png");
        string fullPath=Path.GetFullPath(png);
        if(!File.Exists(fullPath))throw new FileNotFoundException("找不到待插入的本地 PNG 文件。",fullPath);
        if(new FileInfo(fullPath).Length>64000000L || (File.GetAttributes(fullPath)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("不是受支持的本地图片或文件超过 64 MB。");
        byte[] bytes=File.ReadAllBytes(fullPath);
        if(bytes.Length<33 ||
           bytes[0]!=0x89 || bytes[1]!=0x50 || bytes[2]!=0x4E || bytes[3]!=0x47 ||
           bytes[4]!=0x0D || bytes[5]!=0x0A || bytes[6]!=0x1A || bytes[7]!=0x0A ||
           Encoding.ASCII.GetString(bytes,12,4)!="IHDR")
            throw new InvalidDataException("待插入文件不是有效的本地 PNG。");
        int headerW=(bytes[16]<<24)|(bytes[17]<<16)|(bytes[18]<<8)|bytes[19];
        int headerH=(bytes[20]<<24)|(bytes[21]<<16)|(bytes[22]<<8)|bytes[23];
        if(headerW<=0 || headerH<=0 || headerW>32767 || headerH>32767 || (long)headerW*headerH>64000000L)throw new InvalidDataException("PNG 头尺寸无效。");
        using(var ms=new MemoryStream(bytes,false))
        using(var img=Image.FromStream(ms,false,true)){
            if(img.Width!=headerW || img.Height!=headerH)throw new InvalidDataException("PNG 解码尺寸与文件头不一致。");
            width=img.Width;height=img.Height;
        }
        return fullPath;
    }

    internal static Dictionary<string,object> BuildInsertMeta(IDictionary<string,object> target,int imageWidth,int imageHeight) {
        double[] targetBounds=ValidateInsertTargetSnapshot(target);
        double[] fitted=FitCenteredBounds(targetBounds,imageWidth,imageHeight);
        var meta=new Dictionary<string,object>();
        foreach(string key in new[]{"docId","docName","sourceLayerId","sourceLayerName","sourceParents","sourceBoardName","docWidth","docHeight","sourceDpi","sourceDepthKey","sourceColorMode","sourceColorProfile","captureHistoryId","boundsSource"}){
            if(target.ContainsKey(key) && target[key]!=null)meta[key]=target[key];
        }
        meta["bounds"]=targetBounds;
        meta["placementBounds"]=fitted;
        meta["variant"]=1;
        meta["variantCount"]=1;
        return meta;
    }

    static double ReadPositiveDouble(IDictionary<string,object> map,string key) {
        object value;
        if(!map.TryGetValue(key,out value) || value==null)return 0;
        double d=Convert.ToDouble(value);
        return double.IsNaN(d)||double.IsInfinity(d)||d<=0?0:d;
    }

}
}
