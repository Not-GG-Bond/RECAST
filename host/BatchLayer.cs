using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
// One outer smart object. New batches share a PSD with native layer comps;
// earlier per-variant PSB batches retain their original switching behavior.
public static class BatchLayer {
    internal const string PreviewValidation=@"var previewLayer=null;
function validatePreview(){
 if(!preview)return;
 if(doc.name!==preview.name||doc.id!==preview.doc||!/^RECAST · [a-f0-9]{32}$/.test(preview.marker))throw Error('后台图层身份已改变');
 for(var n=0;n<doc.artLayers.length;n++){var candidate=doc.artLayers[n];if(candidate.id===preview.layer){previewLayer=candidate;break;}}
 if(!previewLayer)return;
 var r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
 if(executeActionGet(r).getInteger(stringIDToTypeID('ID'))!==preview.history || previewLayer.name!==preview.marker || previewLayer.kind!==LayerKind.NORMAL || previewLayer.allLocked || previewLayer.id===oldLayer.id){
  // Normal editing on B while a result is pending must not block placement.
  // Preserve altered user layers. Never remove an unverified preview.
  if(preview.written)throw Error('后台图层已改动，已保留原始结果');
  previewLayer=null;
 }
}
";
    // Freeze every ancestor ID: a group can move across artboards without changing its own ID.
    internal const string TargetGuard=@"
function parentPath(layer){var ids=[],p=layer.parent;while(p && p.typename==='LayerSet'){ids.push(p.id);p=p.parent;}return ids.join('/');}
function verifyDocument(doc,meta){
 if(meta.sourceDpi && Math.abs(doc.resolution-meta.sourceDpi)>0.01)throw new Error('LINK_TARGET: 文档分辨率已改变。');
 if(meta.sourceDepthKey && String(doc.bitsPerChannel)!==meta.sourceDepthKey)throw new Error('LINK_TARGET: 文档位深已改变。');
 if(meta.sourceColorMode && String(doc.mode||'').replace(/^DocumentMode\./,'')!==meta.sourceColorMode)throw new Error('LINK_TARGET: 文档色彩模式已改变。');
 if(meta.sourceColorProfile){var profile='';try{profile=String(doc.colorProfileName||'');}catch(e){profile='untagged';}if(profile!==meta.sourceColorProfile)throw new Error('LINK_TARGET: 文档色彩配置已改变。');}
}
function requireAnchor(doc,meta,find){
 verifyDocument(doc,meta);
 var anchor=meta.sourceLayerId?find(doc,meta.sourceLayerId):null;
 if(!anchor || (typeof meta.sourceParents!=='undefined' && parentPath(anchor)!==meta.sourceParents))throw new Error('LINK_TARGET: 原图层已删除或所在画板、组已改变。已暂停回填，图片保留在本机。');
 return anchor;
}
function verifyTarget(target,meta){
 if(target){verifyDocument(app.activeDocument,meta);if(target.allLocked)throw new Error('LINK_TARGET: 结果层已锁定。');}
 if(target && (meta.requiresLayerMask || meta.layerMaskFile || (meta.correction && meta.correction.separateLayerMask))){
  var desc=descriptor(target),key=stringIDToTypeID('hasUserMask');
  if(!desc.hasKey(key) || !desc.getBoolean(key))throw new Error('LINK_MASK: 结果图层的蒙版已删除，已停止替换。');
 }
 var expected=meta.expectedContext;
 if(!expected){
  if(target && typeof meta.sourceParents!=='undefined' && parentPath(target)!==meta.sourceParents)throw new Error('LINK_TARGET: 结果层所在画板或组已改变。');
  return;
 }
 var hr=new ActionReference();hr.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
 if(!target || app.activeDocument.activeLayer.id!==target.id || target.id!==expected.layerId || parentPath(target)!==expected.parentPath || executeActionGet(hr).getInteger(stringIDToTypeID('ID'))!==expected.historyId)throw new Error('LINK_TARGET: 目标图层已改变，请重新选择方案。');
}
";
    // File identity belongs to the whole batch. An on-demand append must not
    // replace a missing or externally edited container with a fresh one.
    internal static string Revision(string path){
        var f=new FileInfo(path);return f.Exists?f.Length+":"+f.LastWriteTimeUtc.Ticks:"";
    }
    internal static void RecordRevision(IEnumerable<FillResult> rows,string image,IDictionary<string,object> meta){
        if(!Shared(meta))return;
        // Placement has already succeeded. Lost metadata must not cause a second write.
        string revision="";
        try{revision=Revision(Path.Combine(Path.GetDirectoryName(image),Json.Str(meta,"containerFile")));}
        catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        foreach(var row in rows)row.Meta["sharedRevision"]=revision.Length>0?revision:"unverified";
    }
    internal static void CheckRevision(string container,IDictionary<string,object> meta){
        string expected=Json.Str(meta,"sharedRevision");
        if(expected.Length>0 && Revision(container)!=expected)throw new InvalidDataException("LINK_TARGET: 共享方案文件已改变或丢失，未覆盖现有图层。");
    }
    public static bool Single(IDictionary<string,object> meta){return Json.Str(meta,"layerMode")=="single";}
    public static bool Shared(IDictionary<string,object> meta){return Json.Str(meta,"containerFormat")=="psd-comps";}
    public static void SetCanvas(IDictionary<string,object> meta,string image,IDictionary<string,object> first=null){
        meta["layerMode"]="single";
        if(first!=null && first.ContainsKey("containerWidth")){meta["containerWidth"]=first["containerWidth"];meta["containerHeight"]=first["containerHeight"];}
        else using(var source=Image.FromFile(image)){meta["containerWidth"]=source.Width;meta["containerHeight"]=source.Height;}
        if(Convert.ToInt32(meta["containerWidth"])>30000 || Convert.ToInt32(meta["containerHeight"])>30000)throw new Exception("共享 PSD 的单边不能超过 30000 像素；生成 PNG 已保留。");
        // A common outer canvas must retain the first variation's document
        // mapping, even when later native sizes round edge padding differently.
        if(first!=null && first.ContainsKey("canvasPlacementBounds"))meta["canvasPlacementBounds"]=first["canvasPlacementBounds"];
        else {var basis=first??meta;meta["canvasPlacementBounds"]=basis.ContainsKey("placementBounds")?basis["placementBounds"]:basis["bounds"];}
        string batch=Json.Str(meta,"batchId");
        if(batch.Length==0)batch=first==null?Path.GetFileNameWithoutExtension(image):Path.GetFileNameWithoutExtension(Json.Str(first,"containerFile")).Replace("-variants","");
        if(Path.GetFileName(batch)!=batch || batch.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new Exception("方案批次路径无效。");
        meta["containerFormat"]="psd-comps";
        meta["containerFile"]=first!=null && Shared(first)?Json.Str(first,"containerFile"):batch+"-variants.psd";
        meta["containerCompName"]="RECAST "+Json.Str(meta,"variant");
    }
    public static int Apply(string image,IDictionary<string,object> meta,int layerId,string[] allowedFiles,bool background=false,string displayCompName=null,IList<SharedVariantInput> append=null){
        using(var returnFrame=PhotoshopRedrawScope.Begin()) {
        if(Shared(meta))return ApplyShared(image,meta,layerId,allowedFiles,background,displayCompName,false,CancellationToken.None,null,append:append).GetAwaiter().GetResult();
        return ApplyLegacy(image,meta,layerId,allowedFiles,background);
        }
    }
    public static Task<int> ApplyAsync(string image,IDictionary<string,object> meta,int layerId,string[] allowedFiles,bool background=false,string displayCompName=null,CancellationToken cancellation=default(CancellationToken),Func<bool> stillValid=null,Dictionary<string,object> displayProof=null,IList<SharedVariantInput> offlineVariants=null){
        CheckContinuation(cancellation,stillValid);
        // COM stays on the caller's STA. Offline PSD assembly and atomic disk
        // commit run off the UI thread so Photoshop never opens/saves/closes a
        // temporary document when variants arrive.
        if(Shared(meta))return ApplyShared(image,meta,layerId,allowedFiles,background,displayCompName,true,cancellation,stillValid,displayProof,offlineVariants);
        return Task.FromResult(Apply(image,meta,layerId,allowedFiles,background,displayCompName));
    }
    static void CheckContinuation(CancellationToken cancellation,Func<bool> stillValid){
        cancellation.ThrowIfCancellationRequested();
        if(stillValid!=null && !stillValid())throw new OperationCanceledException("载入环境已变化，结果已保留，未继续写入 Photoshop。");
    }
    public static async Task<bool> PrepareOfflineAsync(string image,IDictionary<string,object> meta,IList<SharedVariantInput> offlineVariants,string displayCompName=null,CancellationToken cancellation=default(CancellationToken)){
        if(!Single(meta) || !Shared(meta) || offlineVariants==null || offlineVariants.Count==0)return false;
        string name=Json.Str(meta,"containerFile"),compName=Json.Str(meta,"containerCompName");
        if(Path.GetFileName(name)!=name || !name.EndsWith("-variants.psd",StringComparison.Ordinal) || compName.Length==0)return false;
        int cw=Convert.ToInt32(meta["containerWidth"]),ch=Convert.ToInt32(meta["containerHeight"]);
        if(cw>30000 || ch>30000)return false;
        string container=Path.Combine(Path.GetDirectoryName(image),name);
        // Idle speculative preparation is create-only. Never replace a user's
        // file or an earlier placement while the original document is inactive.
        if(File.Exists(container) || Json.Str(meta,"sharedRevision").Length>0)return false;
        string temporary=Path.Combine(Path.GetDirectoryName(container),"."+Path.GetFileNameWithoutExtension(container)+"-"+Guid.NewGuid().ToString("N")+".pending.psd");
        double[] canvasBounds=BoundsArray(meta,"canvasPlacementBounds")??BoundsArray(meta,"placementBounds")??BoundsArray(meta,"bounds");
        string activeComp=string.IsNullOrEmpty(displayCompName)?compName:displayCompName;
        try{
            await Task.Run(()=>{SharedPsdBuilder.Build(temporary,cw,ch,canvasBounds,offlineVariants,activeComp);},cancellation);
            if(new FileInfo(temporary).Length>=2L*1024*1024*1024)return false;
            await Task.Run(()=>CommitSharedFileCore(temporary,container,cancellation,""),cancellation);
            meta["sharedRevision"]=Revision(container);
            return true;
        }catch(FileNotFoundException){return false;}
        finally{try{if(File.Exists(temporary))File.Delete(temporary);}catch{}}
    }
    static double[] BoundsArray(IDictionary<string,object> meta,string key){
        if(meta==null || !meta.ContainsKey(key))return null;
        var arr=Json.Array(meta,key);if(arr.Length!=4)return null;
        return new[]{Convert.ToDouble(arr[0]),Convert.ToDouble(arr[1]),Convert.ToDouble(arr[2]),Convert.ToDouble(arr[3])};
    }
    // Rebuild small plugin-owned containers only if the previous PSD is
    // byte-identical to a fresh render of *all* known embedded siblings.
    // Keep PNGs read-locked across both builds. Native/edited PSDs fall back
    // to Photoshop's normal append, never an unverified full replacement.
    internal static bool StageAppend(string container,string temp,IDictionary<string,object> meta,IList<SharedVariantInput> inputs){
        if(inputs==null || inputs.Count<2 || inputs.Count>10 || !File.Exists(container) || Json.Str(meta,"sharedRevision").Length==0)return false;
        CheckRevision(container,meta);
        int w=Convert.ToInt32(meta["containerWidth"]),h=Convert.ToInt32(meta["containerHeight"]);
        if(w<=0 || h<=0 || (long)w*h*inputs.Count>6000000 || new FileInfo(container).Length>64000000)return false;
        var bounds=BoundsArray(meta,"canvasPlacementBounds")??BoundsArray(meta,"placementBounds")??BoundsArray(meta,"bounds");
        var files=new List<FileStream>();var items=new List<SharedVariantInput>(inputs);
        var next=items[items.Count-1];items.RemoveAt(items.Count-1);
        if(next.CompName!=Json.Str(meta,"containerCompName") || bounds==null)return false;
        try{
            foreach(var input in inputs){
                if(!File.Exists(input.ImagePath) || (File.GetAttributes(input.ImagePath)&FileAttributes.ReparsePoint)!=0)return false;
                files.Add(File.Open(input.ImagePath,FileMode.Open,FileAccess.Read,FileShare.Read));
            }
            SharedPsdBuilder.Build(temp,w,h,bounds,items,items[0].CompName);
            using(var a=File.OpenRead(temp))using(var b=File.OpenRead(container)){
                if(a.Length!=b.Length)return false;
                var x=new byte[65536];var y=new byte[x.Length];int n;
                while((n=a.Read(x,0,x.Length))>0){if(b.Read(y,0,n)!=n)return false;for(int i=0;i<n;i++)if(x[i]!=y[i])return false;}
            }
            items.Add(next);items.Sort((a,b)=>a.VariantNumber.CompareTo(b.VariantNumber));
            SharedPsdBuilder.Build(temp,w,h,bounds,items,items[0].CompName);return true;
        }catch(FileNotFoundException){return false;}
        finally{foreach(var f in files)f.Dispose();}
    }
    static async Task<int> ApplyShared(string image,IDictionary<string,object> meta,int layerId,string[] allowedFiles,bool background,string displayCompName,bool asynchronousCommit,CancellationToken cancellation,Func<bool> stillValid,Dictionary<string,object> displayProof=null,IList<SharedVariantInput> offlineVariants=null,IList<SharedVariantInput> append=null){
        if(!Single(meta))throw new Exception("这批方案不是单图层格式。");
        string name=Json.Str(meta,"containerFile"),compName=Json.Str(meta,"containerCompName");
        if(Path.GetFileName(name)!=name || !name.EndsWith("-variants.psd",StringComparison.Ordinal) || compName.Length==0)throw new Exception("方案容器路径无效。");
        string container=Path.Combine(Path.GetDirectoryName(image),name);
        if(Convert.ToInt32(meta["containerWidth"])>30000 || Convert.ToInt32(meta["containerHeight"])>30000)throw new Exception("共享 PSD 的单边不能超过 30000 像素；生成 PNG 已保留。");
        if(File.Exists(container) && new FileInfo(container).Length>=2L*1024*1024*1024)throw new Exception("共享 PSD 已达到 2 GB 上限；生成 PNG 与已有方案已保留。");
        string temporary=Path.Combine(Path.GetDirectoryName(container),"."+Path.GetFileNameWithoutExtension(container)+"-"+Guid.NewGuid().ToString("N")+".pending.psd");
        string baseline=Revision(container);
        CheckRevision(container,meta);
        if(layerId==0 && baseline.Length>0 && Json.Str(meta,"sharedRevision").Length==0)
            throw new InvalidDataException("LINK_TARGET: 已存在未核对的共享 PSD，未覆盖原文件。");
        string layerMaskPath=VariantPreview.RequireMask(image,meta);
        string script="var preview="+Json.Encode(displayProof)+",meta="+Json.Encode(meta)+",displayCompName="+Json.Encode(displayCompName??"")+",imagePath="+Json.Encode(image)+",layerMaskPath="+Json.Encode(layerMaskPath)+",containerPath="+Json.Encode(container)+",temporaryPath="+Json.Encode(temporary)+",layerId="+layerId+",allowed="+Json.Encode(allowedFiles)+",background="+(background?"true":"false")+";\n"+@"
var previous=app.documents.length?app.activeDocument:null,doc=null;
for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===meta.docId && app.documents[i].name===meta.docName){doc=app.documents[i];break;}
if(!doc)throw new Error('原文档已关闭或更名，方案仍保存在本机。');
if(!background && doc!==previous)throw new Error('请先切回生成这些方案的原文档。');
if(typeof meta.docWidth!=='undefined' && !(Math.abs(doc.width.as('px')-meta.docWidth)<=0.01 && Math.abs(doc.height.as('px')-meta.docHeight)<=0.01))throw new Error('画布尺寸已变化，请恢复尺寸或按新画布重新生成。');
var oldLayer=doc.activeLayer,oldChannels=doc.activeChannels,oldUnits=app.preferences.rulerUnits,oldDialogs=app.displayDialogs,copy=null,selectionChannel=null,selectionStored=false,target=null,before=null,compId=0,stage='检查图层';
function find(parent,id){
 try{if(parent===doc && doc.activeLayer && doc.activeLayer.id===id)return doc.activeLayer;}catch(noActive){}
 for(var i=0;i<parent.layers.length;i++){var l=parent.layers[i];if(l.id===id)return l;if(l.typename==='LayerSet'){var child=find(l,id);if(child)return child;}}
 return null;
}
function descriptor(layer){var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),layer.id);return executeActionGet(r);}
function recoverBindingTree(parent){
 var found=null;
 for(var i=0;i<parent.layers.length;i++){
  var layer=parent.layers[i],candidate=null;
  if(layer.typename==='LayerSet')candidate=recoverBindingTree(layer);
  else if(layer.kind===LayerKind.SMARTOBJECT){
   var q=descriptor(layer),key=stringIDToTypeID('smartObject');
   if(q.hasKey(key) && q.getObjectValue(key).getString(stringIDToTypeID('fileReference'))===meta.containerFile)candidate=layer;
  }
  if(candidate){if(found)throw new Error('本批次有多个结果图层副本，无法确认回填目标；未新建或覆盖图层。');found=candidate;}
 }
 return found;
}
function recoverBinding(parent){
 var dup='本批次有多个结果图层副本，无法确认回填目标；未新建或覆盖图层。';
 if(parent===doc && app.activeDocument===doc){
  try{
   var dr=new ActionReference(),countKey=stringIDToTypeID('numberOfLayers'),kindKey=stringIDToTypeID('layerKind'),soKey=stringIDToTypeID('smartObject'),refKey=stringIDToTypeID('fileReference'),idKey=stringIDToTypeID('layerID'),prpr=charIDToTypeID('Prpr'),lyr=charIDToTypeID('Lyr ');
   dr.putProperty(prpr,countKey);dr.putEnumerated(charIDToTypeID('Dcmn'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
   var count=executeActionGet(dr).getInteger(countKey),matchId=0;
   if(!(count>0))throw Error('NO_LAYER_COUNT');
   for(var idx=1;idx<=count;idx++){
    var kr=new ActionReference();kr.putProperty(prpr,kindKey);kr.putIndex(lyr,idx);
    var kd=executeActionGet(kr);
    if(!kd.hasKey(kindKey))throw new Error('NO_KIND');
    var kind=kd.getInteger(kindKey);if(kind<1 || kind>13)throw Error('UNKNOWN_KIND');
    if(kind!==5)continue;
    var sr=new ActionReference();sr.putIndex(lyr,idx);
    var q=executeActionGet(sr);
    if(!q.hasKey(soKey))throw Error('NO_SMART_OBJECT');
    if(q.getObjectValue(soKey).getString(refKey)===meta.containerFile){
     var lid=q.getInteger(idKey);
     if(matchId)throw new Error(dup);
     matchId=lid;
    }
   }
   if(!matchId)return null;
   var matched=find(doc,matchId);
   if(matched)return matched;
  }catch(fallback){if(fallback && fallback.message===dup)throw fallback;}
 }
 return recoverBindingTree(parent);
}
function findComp(layer,name){
 var q=descriptor(layer),key=stringIDToTypeID('smartObjectMore');if(!q.hasKey(key))return 0;
 var more=q.getObjectValue(key),info=stringIDToTypeID('compInfo');if(!more.hasKey(info))return 0;
 var list=more.getObjectValue(info).getList(stringIDToTypeID('compList'));
 for(var i=0;i<list.count;i++){var c=list.getObjectValue(i);if(c.getString(stringIDToTypeID('name'))===name)return c.getInteger(stringIDToTypeID('ID'));}return 0;
}
function pixelSnap(value){
 var key=stringIDToTypeID('toolsPreferences'),snap=stringIDToTypeID('transformsSnapToPixels'),ref=new ActionReference();ref.putProperty(charIDToTypeID('Prpr'),key);ref.putEnumerated(charIDToTypeID('capp'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
 if(!arguments.length)return executeActionGet(ref).getObjectValue(key).getBoolean(snap);
 var p=new ActionDescriptor(),settings=new ActionDescriptor();p.putReference(charIDToTypeID('null'),ref);settings.putBoolean(snap,value);p.putObject(charIDToTypeID('T   '),key,settings);executeAction(charIDToTypeID('setd'),p,DialogModes.NO);
}
function fit(layer,bounds){
 var oldSnap=pixelSnap();try{
 if(oldSnap)pixelSnap(false);
 var t=descriptor(layer).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform'));
 var w=Math.sqrt(Math.pow(t.getDouble(2)-t.getDouble(0),2)+Math.pow(t.getDouble(3)-t.getDouble(1),2)),h=Math.sqrt(Math.pow(t.getDouble(6)-t.getDouble(0),2)+Math.pow(t.getDouble(7)-t.getDouble(1),2));
 if(w!==bounds[2]-bounds[0] || h!==bounds[3]-bounds[1])layer.resize((bounds[2]-bounds[0])/w*100,(bounds[3]-bounds[1])/h*100,AnchorPosition.MIDDLECENTER);
 t=descriptor(layer).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform'));
 if(bounds[0]+bounds[2]!==t.getDouble(0)+t.getDouble(4) || bounds[1]+bounds[3]!==t.getDouble(1)+t.getDouble(5))layer.translate(UnitValue((bounds[0]+bounds[2]-t.getDouble(0)-t.getDouble(4))/2,'px'),UnitValue((bounds[1]+bounds[3]-t.getDouble(1)-t.getDouble(5))/2,'px'));
 }finally{if(oldSnap)pixelSnap(oldSnap);}
}
function place(file){var doc=app.activeDocument,holder=doc.artLayers.add(),holderId=holder.id;try{var p=new ActionDescriptor();p.putPath(charIDToTypeID('null'),new File(file));executeAction(charIDToTypeID('Plc '),p,DialogModes.NO);var placed=doc.activeLayer;if(placed.id!==holderId)try{holder.remove();}catch(ignoreEmptyHolder){}return placed;}catch(error){try{holder.remove();}catch(ignoreHolder){}throw error;}}
function attachLayerMask(targetLayer,maskFile,bounds){
 if(!maskFile)return;
 var maskLayer=place(maskFile);
 try{
  fit(maskLayer,bounds);
  var td=new ActionDescriptor(),tr=new ActionReference(),trsp=new ActionReference();
  tr.putProperty(charIDToTypeID('Chnl'),charIDToTypeID('fsel'));td.putReference(charIDToTypeID('null'),tr);
  trsp.putEnumerated(charIDToTypeID('Chnl'),charIDToTypeID('Chnl'),charIDToTypeID('Trsp'));td.putReference(charIDToTypeID('T   '),trsp);
  executeAction(charIDToTypeID('setd'),td,DialogModes.NO);
  maskLayer.remove();maskLayer=null;
  doc.activeLayer=targetLayer;
  var mk=new ActionDescriptor(),atRef=new ActionReference();
  mk.putClass(charIDToTypeID('Nw  '),charIDToTypeID('Chnl'));
  atRef.putEnumerated(charIDToTypeID('Chnl'),charIDToTypeID('Chnl'),charIDToTypeID('Msk '));
  mk.putReference(charIDToTypeID('At  '),atRef);
  mk.putEnumerated(charIDToTypeID('Usng'),charIDToTypeID('UsrM'),charIDToTypeID('RvlS'));
  executeAction(charIDToTypeID('Mk  '),mk,DialogModes.NO);
  doc.selection.deselect();
 }finally{if(maskLayer)try{maskLayer.remove();}catch(ignoreMaskLayer){}}
}
"+PreviewValidation+@"
"+TargetGuard+@"
var applied=false;
function apply(){
 try{
 if(!target){
  var selected=false;try{doc.selection.bounds;selected=true;}catch(noSelection){}
  // Keep the user's selection in this document, within the same undo step.
  // A separate grayscale document causes needless visible document changes.
  if(selected){selectionChannel=doc.channels.add();selectionChannel.name='RECAST Temporary Selection';doc.selection.store(selectionChannel,SelectionType.REPLACE);selectionStored=true;doc.activeChannels=oldChannels;}
 }
 if(target){
  doc.activeLayer=target;
  if(!findComp(target,meta.containerCompName)){var p=new ActionDescriptor();p.putPath(charIDToTypeID('null'),new File(containerPath));executeAction(stringIDToTypeID('placedLayerReplaceContents'),p,DialogModes.NO);}
 }else{target=place(containerPath);target.name='RECAST · 生成方案';target.move(anchor,ElementPlacement.PLACEBEFORE);var placeBounds=meta.canvasPlacementBounds || meta.placementBounds || meta.bounds;fit(target,placeBounds);if(typeof layerMaskPath!=='undefined' && layerMaskPath)attachLayerMask(target,layerMaskPath,placeBounds);}
 compId=findComp(target,meta.containerCompName);if(!compId)throw new Error('生成方案不在智能对象的图层复合中。');
 var displayCompId=displayCompName?findComp(target,displayCompName):compId;if(!displayCompId)throw new Error('之前选中的方案已不可用，未切换到新方案。');
 var set=new ActionDescriptor(),ref=new ActionReference();ref.putEnumerated(charIDToTypeID('Lyr '),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));set.putReference(charIDToTypeID('null'),ref);set.putInteger(stringIDToTypeID('compID'),displayCompId);executeAction(stringIDToTypeID('setPlacedLayerComp'),set,DialogModes.NO);
 if(descriptor(target).getObjectValue(stringIDToTypeID('smartObjectMore')).getInteger(stringIDToTypeID('comp'))!==displayCompId)throw new Error('智能对象未切换到目标方案。');
 if(previewLayer)previewLayer.remove();
 }finally{
  try{if(selectionStored)doc.selection.load(selectionChannel,SelectionType.REPLACE);}
  finally{try{doc.activeChannels=oldChannels;}finally{if(selectionChannel)selectionChannel.remove();}}
 }
 applied=true;
}
try{
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;if(app.activeDocument!==doc)app.activeDocument=doc;
 if(layerId){
  target=find(doc,layerId);if(!target || target.typename!=='ArtLayer' || target.kind!==LayerKind.SMARTOBJECT)throw new Error('这批方案的图层已删除或被替换；PNG 仍在“结果”目录。');
  var reference=descriptor(target).getObjectValue(stringIDToTypeID('smartObject')).getString(stringIDToTypeID('fileReference')),valid=false;
  for(var i=0;i<allowed.length;i++)if(reference===allowed[i])valid=true;
  if(!valid)throw new Error('这批方案的图层内容已被替换，为保护修改，未覆盖它。');
 }else{
  // A successful PS transaction can lose its reply or saved layer binding.
  // The random batch container identity survives on the placed smart object.
  // Recover only one exact match inside the frozen target document; copied
  // matches are ambiguous. An explicit missing layer never enters this path.
  target=recoverBinding(doc);
 }
 var anchor=target?null:requireAnchor(doc,meta,find);
 verifyTarget(target,meta);
 var file=new File(containerPath);
 // A copied/reopened document can switch its embedded comps without opening
 // the external PSD. Only a newly arriving variation updates that container.
 if(!commitReady && (!target || !findComp(target,meta.containerCompName))){
  stage='准备共享方案';
  if(file.exists)for(var oi=0;oi<app.documents.length;oi++){var opened=app.documents[oi],same=false;try{same=opened.fullName.fsName.toLowerCase()===file.fsName.toLowerCase();}catch(noPath){}if(same)throw new Error('共享方案 PSD 正在手动编辑；请先保存并关闭该结果文件，生成 PNG 已保留。');}
  if(typeof appendReady!=='undefined' && appendReady && target && file.exists)return {requiresCommit:true};
  copy=file.exists?app.open(file):app.documents.add(UnitValue(meta.containerWidth,'px'),UnitValue(meta.containerHeight,'px'),72,'RECAST Variants',NewDocumentMode.RGB,DocumentFill.TRANSPARENT,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1');
  var existing=null;try{existing=copy.layerComps.getByName(meta.containerCompName);}catch(noComp){}
  if(!existing){
   stage='放入原生图片';var empty=copy.layerComps.length===0 && copy.layers.length===1?copy.activeLayer:null,emptyId=empty?empty.id:0,inner=place(imagePath);inner.name=meta.containerCompName;if(empty && emptyId!==inner.id && copy.layers.length>1)empty.remove();
   var canvasBounds=meta.canvasPlacementBounds || meta.placementBounds || meta.bounds,imageBounds=meta.placementBounds || meta.bounds,sx=meta.containerWidth/(canvasBounds[2]-canvasBounds[0]),sy=meta.containerHeight/(canvasBounds[3]-canvasBounds[1]);
   fit(inner,[(imageBounds[0]-canvasBounds[0])*sx,(imageBounds[1]-canvasBounds[1])*sy,(imageBounds[2]-canvasBounds[0])*sx,(imageBounds[3]-canvasBounds[1])*sy]);
   // Layer comps do not know the visibility of layers added later. Recapture
   // every older comp so a new arrival cannot cover its chosen source image.
   for(var c=0;c<copy.layerComps.length;c++){
    var comp=copy.layerComps[c];for(var j=0;j<copy.layers.length;j++)copy.layers[j].visible=false;
    copy.layers.getByName(comp.name).visible=true;comp.recapture();
   }
   for(var j=0;j<copy.layers.length;j++)copy.layers[j].visible=false;inner.visible=true;copy.activeLayer=inner;
   existing=copy.layerComps.add(meta.containerCompName,'RECAST variation '+meta.variant,false,false,true);
   existing.apply();stage='保存共享方案';var save=new PhotoshopSaveOptions();save.layers=true;save.embedColorProfile=true;save.alphaChannels=true;
   copy.saveAs(new File(temporaryPath),save,true,Extension.LOWERCASE);copy.close(SaveOptions.DONOTSAVECHANGES);copy=null;app.activeDocument=doc;return {requiresCommit:true};
  }
  copy.close(SaveOptions.DONOTSAVECHANGES);copy=null;app.activeDocument=doc;
 }
 validatePreview();before=doc.activeHistoryState;stage='更新结果图层';try{doc.suspendHistory('RECAST · 方案 '+meta.variant,'apply()');if(!applied)throw Error('LINK_TARGET: Photoshop did not finish placement');}catch(error){try{doc.activeHistoryState=before;}catch(ignoreRollback){}throw error;}
 return {layerId:target.id,compId:compId};
}catch(error){throw new Error(stage+'：'+error.message);}finally{
 try{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);}catch(ignoreCopy){}
 try{if(app.activeDocument!==doc)app.activeDocument=doc;doc.activeLayer=oldLayer;doc.activeChannels=oldChannels;}catch(ignoreLayer){}
 try{if(previous && app.activeDocument!==previous)app.activeDocument=previous;}catch(ignorePrevious){}
 app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;
}";
        try{
            // The single auto-claimed variant may already be prepacked while
            // another document was active. Its revision was validated above.
            bool builtOffline=layerId==0 && baseline.Length>0 && Json.Str(meta,"_offlinePrepackSig").Length>0 &&
                offlineVariants!=null && offlineVariants.Count==1 && offlineVariants[0].CompName==compName;
            if(!builtOffline && offlineVariants!=null && offlineVariants.Count>0){
                int cw=Convert.ToInt32(meta["containerWidth"]),ch=Convert.ToInt32(meta["containerHeight"]);
                double[] canvasBounds=BoundsArray(meta,"canvasPlacementBounds")??BoundsArray(meta,"placementBounds")??BoundsArray(meta,"bounds");
                string activeComp=string.IsNullOrEmpty(displayCompName)?compName:displayCompName;
                try{
                    if(asynchronousCommit)await Task.Run(()=>{SharedPsdBuilder.Build(temporary,cw,ch,canvasBounds,offlineVariants,activeComp);},cancellation);
                    else SharedPsdBuilder.Build(temporary,cw,ch,canvasBounds,offlineVariants,activeComp);
                    if(new FileInfo(temporary).Length>=2L*1024*1024*1024)throw new Exception("共享 PSD 达到 2 GB 上限；生成 PNG 与已有方案已保留。");
                    if(asynchronousCommit)await Task.Run(()=>CommitSharedFileCore(temporary,container,cancellation,baseline),cancellation);
                    else CommitSharedFileCore(temporary,container,cancellation,baseline);
                    meta["sharedRevision"]=Revision(container);
                    CheckContinuation(cancellation,stillValid);
                    builtOffline=true;
                }catch(FileNotFoundException){
                    // A manually deleted earlier sibling PNG falls back to the
                    // legacy in-Photoshop container update path.
                    if(File.Exists(temporary))try{File.Delete(temporary);}catch{}
                }
            }
            // Reuse the native first pass for document, layer, history, mask and
            // open-file checks. Commit only after the script returns requiresCommit.
            if(layerId>0 && !background && append!=null && !builtOffline){
                if(StageAppend(container,temporary,meta,append))script="var appendReady=true;\n"+script;
                else if(File.Exists(temporary))File.Delete(temporary);
            }
            // When the PSD was built offline and we are already on the target
            // document, Photoshop opens no temporary document and performs no
            // activeDocument switch, so skip the full-screen redraw shield.
            var run=typeof(Photoshop).GetMethod(builtOffline && !background?"Run":"RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic);
            var result=run.Invoke(null,new object[]{(builtOffline?"var commitReady=true;\n":"var commitReady=false;\n")+script}) as Dictionary<string,object>;
            if(result==null)throw new PhotoshopOutcomeUnknownException();
            if(Json.Bool(result,"requiresCommit")){
                if(layerId>0)CheckRevision(container,meta);
                if(new FileInfo(temporary).Length>=2L*1024*1024*1024)throw new Exception("共享 PSD 达到 2 GB 上限；生成 PNG 与已有方案已保留。");
                if(asynchronousCommit)await Task.Run(()=>CommitSharedFileCore(temporary,container,cancellation,baseline),cancellation);
                else CommitSharedFileCore(temporary,container,cancellation,baseline);
                if(layerId==0)meta["sharedRevision"]=Revision(container);
                // The user can edit, close the target, or exit the host while
                // the disk commit waits. Never resume using a stale host lease.
                // The script also revalidates document, geometry and layer ID.
                CheckContinuation(cancellation,stillValid);
                result=run.Invoke(null,new object[]{"var commitReady=true;\n"+script}) as Dictionary<string,object>;
            }
            if(result==null || !result.ContainsKey("compId") || !result.ContainsKey("layerId"))throw new PhotoshopOutcomeUnknownException();
            int placed=Photoshop.PlacementId(result["layerId"]);
            meta["containerCompId"]=Photoshop.PlacementId(result["compId"]);return placed;
        }catch(TargetInvocationException ex){throw ex.InnerException??ex;}
        finally{try{if(File.Exists(temporary))File.Delete(temporary);}catch{}}
    }
    static void CommitSharedFile(string temporary,string container){
        CommitSharedFileCore(temporary,container,CancellationToken.None);
    }
    static void CommitSharedFileCore(string temporary,string container,CancellationToken cancellation,string expected=null){
        // Photoshop can return from Close just before Windows releases the PSD
        // handle. Retry only sharing/lock violations at this atomic file stage;
        // never replay a successful Photoshop script or rebuild a variation.
        for(int attempt=0;;attempt++)try{
            cancellation.ThrowIfCancellationRequested();
            if(expected!=null && Revision(container)!=expected)throw new InvalidDataException("LINK_TARGET: 等待写入时共享 PSD 已改变，未覆盖文件。");
            if(expected=="" || (expected==null && !File.Exists(container)))File.Move(temporary,container);
            else File.Replace(temporary,container,null);
            return;
        }catch(IOException error){
            int code=Marshal.GetHRForException(error)&0xffff;
            if((code!=32 && code!=33) || attempt>=12)throw;
            if(cancellation.WaitHandle.WaitOne(50))cancellation.ThrowIfCancellationRequested();
        }
    }
    static int ApplyLegacy(string image,IDictionary<string,object> meta,int layerId,string[] allowedFiles,bool background){
        if(VariantPreview.MaskRequired(meta))throw new InvalidDataException("LINK_MASK: 旧容器不支持独立蒙版，已停止回填。");
        if(!Single(meta))throw new Exception("这批方案不是单图层格式。");
        string name=Json.Str(meta,"containerFile");if(Path.GetFileName(name)!=name || !name.EndsWith("-variant.psb",StringComparison.Ordinal))throw new Exception("方案容器路径无效。");
        string container=Path.Combine(Path.GetDirectoryName(image),name);
        string script="var meta="+Json.Encode(meta)+",imagePath="+Json.Encode(image)+",containerPath="+Json.Encode(container)+",layerId="+layerId+",allowed="+Json.Encode(allowedFiles)+",background="+(background?"true":"false")+";\n"+@"
var previous=app.documents.length?app.activeDocument:null,doc=null;
for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===meta.docId && app.documents[i].name===meta.docName){doc=app.documents[i];break;}
if(!doc)throw new Error('原文档已关闭或更名，方案仍保存在本机。');
if(!background && doc!==previous)throw new Error('请先切回生成这些方案的原文档。');
if(typeof meta.docWidth!=='undefined' && !(Math.abs(doc.width.as('px')-meta.docWidth)<=0.01 && Math.abs(doc.height.as('px')-meta.docHeight)<=0.01))throw new Error('画布尺寸已变化，请恢复尺寸或按新画布重新生成。');
var oldLayer=doc.activeLayer,oldChannels=doc.activeChannels,oldUnits=app.preferences.rulerUnits,oldDialogs=app.displayDialogs,copy=null,selectionChannel=null,selectionStored=false,target=null,before=null,stage='检查图层';
function find(parent,id){for(var i=0;i<parent.layers.length;i++){var l=parent.layers[i];if(l.id===id)return l;if(l.typename==='LayerSet'){var child=find(l,id);if(child)return child;}}return null;}
function descriptor(layer){var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),layer.id);return executeActionGet(r);}
function pixelSnap(value){
 var key=stringIDToTypeID('toolsPreferences'),snap=stringIDToTypeID('transformsSnapToPixels'),ref=new ActionReference();ref.putProperty(charIDToTypeID('Prpr'),key);ref.putEnumerated(charIDToTypeID('capp'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
 if(!arguments.length)return executeActionGet(ref).getObjectValue(key).getBoolean(snap);
 var p=new ActionDescriptor(),settings=new ActionDescriptor();p.putReference(charIDToTypeID('null'),ref);settings.putBoolean(snap,value);p.putObject(charIDToTypeID('T   '),key,settings);executeAction(charIDToTypeID('setd'),p,DialogModes.NO);
}
function fit(layer,bounds){
 var oldSnap=pixelSnap();
 try{
 if(oldSnap)pixelSnap(false);
 var t=descriptor(layer).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform'));
 var w=Math.sqrt(Math.pow(t.getDouble(2)-t.getDouble(0),2)+Math.pow(t.getDouble(3)-t.getDouble(1),2)),h=Math.sqrt(Math.pow(t.getDouble(6)-t.getDouble(0),2)+Math.pow(t.getDouble(7)-t.getDouble(1),2));
 layer.resize((bounds[2]-bounds[0])/w*100,(bounds[3]-bounds[1])/h*100,AnchorPosition.MIDDLECENTER);
 t=descriptor(layer).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform'));
 layer.translate(UnitValue((bounds[0]+bounds[2]-t.getDouble(0)-t.getDouble(4))/2,'px'),UnitValue((bounds[1]+bounds[3]-t.getDouble(1)-t.getDouble(5))/2,'px'));
 }finally{if(oldSnap)pixelSnap(oldSnap);}
}
function place(file){var doc=app.activeDocument,holder=doc.artLayers.add(),holderId=holder.id;try{var p=new ActionDescriptor();p.putPath(charIDToTypeID('null'),new File(file));executeAction(charIDToTypeID('Plc '),p,DialogModes.NO);var placed=doc.activeLayer;if(placed.id!==holderId)try{holder.remove();}catch(ignoreEmptyHolder){}return placed;}catch(error){try{holder.remove();}catch(ignoreHolder){}throw error;}}
"+TargetGuard+@"
function apply(){
 try{
 if(!target){
  var selected=false;try{doc.selection.bounds;selected=true;}catch(noSelection){}
  if(selected){selectionChannel=doc.channels.add();selectionChannel.name='RECAST Temporary Selection';doc.selection.store(selectionChannel,SelectionType.REPLACE);selectionStored=true;doc.activeChannels=oldChannels;}
 }
 if(target){doc.activeLayer=target;var p=new ActionDescriptor();p.putPath(charIDToTypeID('null'),new File(containerPath));executeAction(stringIDToTypeID('placedLayerReplaceContents'),p,DialogModes.NO);}
 else {target=place(containerPath);target.name='RECAST · 生成方案';target.move(anchor,ElementPlacement.PLACEBEFORE);fit(target,meta.canvasPlacementBounds || meta.placementBounds || meta.bounds);}
 }finally{
  try{if(selectionStored)doc.selection.load(selectionChannel,SelectionType.REPLACE);}
  finally{try{doc.activeChannels=oldChannels;}finally{if(selectionChannel)selectionChannel.remove();}}
 }
}
try{
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;if(app.activeDocument!==doc)app.activeDocument=doc;
 if(layerId){
  target=find(doc,layerId);
  if(!target || target.typename!=='ArtLayer' || target.kind!==LayerKind.SMARTOBJECT)throw new Error('这批方案的图层已删除或被替换；PNG 仍在“结果”目录。');
  var reference=descriptor(target).getObjectValue(stringIDToTypeID('smartObject')).getString(stringIDToTypeID('fileReference')),valid=false;
  for(var i=0;i<allowed.length;i++)if(reference===allowed[i])valid=true;
  if(!valid)throw new Error('这批方案的图层内容已被替换，为保护修改，未覆盖它。');
 }
 var anchor=target?null:requireAnchor(doc,meta,find);
 verifyTarget(target,meta);
 var file=new File(containerPath);
 if(!file.exists){
  stage='创建方案容器';copy=app.documents.add(UnitValue(meta.containerWidth,'px'),UnitValue(meta.containerHeight,'px'),72,'RECAST Variant',NewDocumentMode.RGB,DocumentFill.TRANSPARENT,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1');
  stage='放入原生图片';var inner=place(imagePath);inner.name='RECAST · 原生像素';stage='适配容器';
  var canvasBounds=meta.canvasPlacementBounds || meta.placementBounds || meta.bounds,imageBounds=meta.placementBounds || meta.bounds;
  var sx=meta.containerWidth/(canvasBounds[2]-canvasBounds[0]),sy=meta.containerHeight/(canvasBounds[3]-canvasBounds[1]);
  fit(inner,[(imageBounds[0]-canvasBounds[0])*sx,(imageBounds[1]-canvasBounds[1])*sy,(imageBounds[2]-canvasBounds[0])*sx,(imageBounds[3]-canvasBounds[1])*sy]);
  stage='保存方案容器';var save=new ActionDescriptor(),format=new ActionDescriptor();format.putBoolean(stringIDToTypeID('maximizeCompatibility'),true);
  save.putObject(charIDToTypeID('As  '),stringIDToTypeID('largeDocumentFormat'),format);save.putPath(charIDToTypeID('In  '),file);save.putBoolean(charIDToTypeID('Cpy '),true);save.putBoolean(stringIDToTypeID('embedProfiles'),true);
  executeAction(charIDToTypeID('save'),save,DialogModes.NO);copy.close(SaveOptions.DONOTSAVECHANGES);copy=null;app.activeDocument=doc;
 }
 before=doc.activeHistoryState;
 stage='更新结果图层';try{doc.suspendHistory('RECAST · 方案 '+meta.variant,'apply()');}
 catch(error){try{doc.activeHistoryState=before;}catch(ignoreRollback){}throw error;}
 return target.id;
}catch(error){throw new Error(stage+'：'+error.message);}finally{
 try{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);}catch(ignoreCopy){}
 try{if(app.activeDocument!==doc)app.activeDocument=doc;doc.activeLayer=oldLayer;doc.activeChannels=oldChannels;}catch(ignoreLayer){}
 try{if(previous && app.activeDocument!==previous)app.activeDocument=previous;}catch(ignorePrevious){}
 app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;
}";
        try{return Photoshop.PlacementId(typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script}));}
        catch(TargetInvocationException ex){throw ex.InnerException??ex;}
    }
}
}
