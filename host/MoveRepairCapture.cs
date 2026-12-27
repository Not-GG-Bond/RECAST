using System;
using System.Collections.Generic;
using System.IO;

namespace PSAICanvas {
public static partial class FillCapture {
    // Only invoked by selecting this skill / pressing Generate. No Tick polling,
    // history rewind or user-layer edits. After capture only, deselect the
    // captured visible selection in that same synchronous transaction.
    public static MoveRepairFrame CaptureMoveRepair(string folder,string session,bool includeLayer){
        Directory.CreateDirectory(folder);string file=Path.Combine(folder,"move-"+Guid.NewGuid().ToString("N")+".png"),layer=file+".layer.png";
        string script=@"
if(!app.documents.length)throw new Error('请先打开需要移动修复的文档。');
var source=app.activeDocument,oldUnits=app.preferences.rulerUnits,oldDialogs=app.displayDialogs,copy=null;
try{
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;
 var w=source.width.as('px'),h=source.height.as('px');if(w*h>64000000)throw new Error('移动修复超过6400万像素。');
 var hr=new ActionReference();hr.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));
 var hid=executeActionGet(hr).getInteger(stringIDToTypeID('ID')),active=source.activeLayer;
 var multiple=1;try{var dr=new ActionReference();dr.putProperty(charIDToTypeID('Prpr'),stringIDToTypeID('targetLayersIDs'));dr.putEnumerated(charIDToTypeID('Dcmn'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));multiple=executeActionGet(dr).getList(stringIDToTypeID('targetLayersIDs')).count;}catch(noCount){}
 if(INCLUDELAYER && (multiple!==1 || active.typename!=='ArtLayer' || active.grouped))throw new Error('请选中一个实际移动的产品图层；多图层或剪贴组暂不能安全归属。');
 var meta={docId:source.id,docName:source.name,sourceLayerId:active.id,docWidth:w,docHeight:h,pixelWidth:w,pixelHeight:h,bounds:[0,0,w,h],selection:false,global:false,expand:false,autoExpand:false,fill:true,moveRepair:true,moveHistoryId:hid};
 var parents=[],ancestor=active.parent;
 while(ancestor && ancestor.typename==='LayerSet'){parents.push(ancestor.id);ancestor=ancestor.parent;}
 meta.sourceParents=parents.join('/');
 var path=[],cursor=active;while(cursor && cursor!==source){var parent=cursor.parent;for(var i=0;i<parent.layers.length;i++)if(parent.layers[i]===cursor){path.unshift(i);break;}cursor=parent;}
 copy=source.duplicate('RECAST Move Snapshot',!INCLUDELAYER);
 if(copy.mode!==DocumentMode.RGB)copy.changeMode(ChangeMode.RGB);copy.bitsPerChannel=BitsPerChannelType.EIGHT;
 copy.convertProfile('sRGB IEC61966-2.1',Intent.RELATIVECOLORIMETRIC,true,true);copy.activeChannels=copy.componentChannels;copy.selection.deselect();
 var options=new PNGSaveOptions();options.compression=4;copy.saveAs(new File(IMAGEPATH),options,true,Extension.LOWERCASE);
 if(INCLUDELAYER){var owner=copy;for(var p=0;p<path.length;p++){var chosen=owner.layers[path[p]];for(var k=0;k<owner.layers.length;k++)owner.layers[k].visible=k===path[p];chosen.visible=true;owner=chosen;}
  copy.saveAs(new File(LAYERPATH),options,true,Extension.LOWERCASE);
 }
 copy.close(SaveOptions.DONOTSAVECHANGES);copy=null;app.activeDocument=source;
 // Release only this captured selection, in the same synchronous transaction.
 // The returned history identity includes our deselect, never a later edit.
 if(INCLUDELAYER){var hadSelection=false;try{source.selection.bounds;hadSelection=true;}catch(noSelection){}
  if(hadSelection)source.selection.deselect(); // A real deselect failure must not be reported as released.
  var finalHistory=new ActionReference();finalHistory.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));meta.moveHistoryId=executeActionGet(finalHistory).getInteger(stringIDToTypeID('ID'));meta.selectionReleaseState=hadSelection?'released':'not-selected';
 }
 return meta;
}finally{try{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);}finally{app.preferences.rulerUnits=oldUnits;app.displayDialogs=oldDialogs;}}
".Replace("INCLUDELAYER",includeLayer?"true":"false").Replace("IMAGEPATH",Json.Encode(file)).Replace("LAYERPATH",Json.Encode(layer));
        try{
            var meta=(Dictionary<string,object>)RunSnapshot(script);meta["photoshopSession"]=session;
            return new MoveRepairFrame{photoshopSession=session,historyId=Json.Str(meta,"moveHistoryId"),documentId=Convert.ToInt32(meta["docId"]),width=Convert.ToInt32(meta["docWidth"]),height=Convert.ToInt32(meta["docHeight"]),layerId=Convert.ToInt32(meta["sourceLayerId"]),target=meta,png=File.ReadAllBytes(file),layerPng=includeLayer?File.ReadAllBytes(layer):null};
        }finally{foreach(string path in new[]{file,layer})try{if(File.Exists(path))File.Delete(path);}catch{}}
    }
    public static bool MoveRepairStillCurrent(MoveRepairFrame frame,string beforeHistory){
        int current,before;if(frame==null || frame.documentId<=0 || frame.layerId<=0 || frame.width<=0 || frame.height<=0 || !int.TryParse(frame.historyId,out current) || !int.TryParse(beforeHistory,out before) || before<=0 || current<=before)return false;
        return Convert.ToBoolean(Run(@"
// Reading a nonactive document's DOM history requires it to be frontmost.
// AM references qualified with the frozen document ID do not (PS 2026 probe).
// Never activate the target or require the user to keep its layer selected.
var d=null;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===DOC){d=app.documents[i];break;}
if(!d || d.name!==NAME || d.width.as('px')!==WIDTH || d.height.as('px')!==HEIGHT)return false;
try{
 var layer=new ActionReference();layer.putIdentifier(charIDToTypeID('Lyr '),LAYER);layer.putIdentifier(charIDToTypeID('Dcmn'),DOC);
 if(executeActionGet(layer).getInteger(stringIDToTypeID('layerID'))!==LAYER)return false;
 var r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));r.putIdentifier(charIDToTypeID('Dcmn'),DOC);
 if(executeActionGet(r).getInteger(stringIDToTypeID('ID'))!==CURRENT)return false;
 var prior=new ActionReference();prior.putIdentifier(charIDToTypeID('HstS'),BEFORE);prior.putIdentifier(charIDToTypeID('Dcmn'),DOC);
 if(executeActionGet(prior).getInteger(stringIDToTypeID('ID'))!==BEFORE)return false;
}catch(missingTargetHistoryOrLayer){return false;}
return true;".Replace("DOC",frame.documentId.ToString()).Replace("LAYER",frame.layerId.ToString()).Replace("NAME",Json.Encode(Json.Str(frame.target,"docName"))).Replace("WIDTH",frame.width.ToString()).Replace("HEIGHT",frame.height.ToString()).Replace("CURRENT",current.ToString()).Replace("BEFORE",before.ToString())));
    }
}
}
