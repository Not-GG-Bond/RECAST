using System;
using System.Collections.Generic;
namespace PSAICanvas {
public static partial class FillCapture {
    const string CheckStudioTarget=@"
if(!app.documents.length)throw Error('请打开原文档，或重新获取画面。');
var d=app.activeDocument,dialogs=app.displayDialogs,g=null,tmp=null,added=null;
if(d.id!==t.docId || d.name!==t.docName || Math.abs(d.width.as('px')-t.docWidth)>.01 || Math.abs(d.height.as('px')-t.docHeight)>.01)throw Error('原文档或画布已切换');
if(t.captureHistoryId){var r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));if(executeActionGet(r).getInteger(stringIDToTypeID('ID'))!==t.captureHistoryId)throw Error('原画面已修改，请重新获取画面。');}
";
    public static void VerifyStudioTarget(Dictionary<string,object> meta){
        Run("var t="+Json.Encode(meta)+";"+CheckStudioTarget+"return true;");
    }
    public static void ImportLayers(Dictionary<string,object> meta,string[] files) {
        Run("var t="+Json.Encode(meta)+",paths="+Json.Encode(files)+";"+CheckStudioTarget+@"
try {
 app.displayDialogs=DialogModes.NO;
 for(var i=0;i<paths.length;i++){
  var f=new File(paths[i]);
  for(var k=0;k<app.documents.length;k++){var path='';try{path=app.documents[k].fullName.fsName;}catch(unsaved){}if(path===f.fsName)throw Error('结果文件已打开');}
  var n=app.documents.length,opened=app.open(f);if(app.documents.length!==n+1)throw Error('未能单独打开结果');tmp=opened;
  if(Math.abs(tmp.width.as('px')-t.docWidth)>.01 || Math.abs(tmp.height.as('px')-t.docHeight)>.01)
   tmp.resizeImage(UnitValue(t.docWidth,'px'),UnitValue(t.docHeight,'px'),d.resolution,ResampleMethod.BICUBIC);
  added=tmp.activeLayer.duplicate(d,ElementPlacement.PLACEATBEGINNING);
  tmp.close(SaveOptions.DONOTSAVECHANGES);tmp=null;app.activeDocument=d;
  if(!g){g=d.layerSets.add();g.name='RECAST · 智能分层';}
  var index=parseInt(f.name,10)-1;
  var item=/^(repair|edit|extract)-(\d+)\.png$/i.exec(f.name);
  added.name=item?((item[1]==='repair'?'补全背景 ':item[1]==='extract'?'提取物体 ':'局部编辑 ')+item[2]):(/^edit-/.test(f.name)?'局部编辑':(index?'前景 '+index:'补全背景'));
  added.move(g,ElementPlacement.INSIDE);added=null;
 }
 d.activeLayer=g;return true;
}catch(e){if(tmp)tmp.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument=d;if(added)added.remove();if(g)g.remove();throw e;}
finally{app.displayDialogs=dialogs;}");
    }
}
}
