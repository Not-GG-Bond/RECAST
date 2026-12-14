param([ValidateSet('open','read','close')][string]$Action,[string]$Record)
$ErrorActionPreference='Stop'
$photoshop=New-Object -ComObject Photoshop.Application
if($Action -eq 'open'){
    $previous=[int]$photoshop.DoJavaScript('app.documents.length?app.activeDocument.id:0')
    $doc=[int]$photoshop.DoJavaScript("app.documents.add(UnitValue(860,'px'),UnitValue(520,'px'),72,'AI Fill rectangle input TEST').id")
    @{doc=$doc;previous=$previous} | ConvertTo-Json | Set-Content -Encoding utf8 -LiteralPath $Record
    $photoshop.DoJavaScript(@'
(function(){
  var s=stringIDToTypeID,make=new ActionDescriptor(),ref=new ActionReference();
  ref.putClass(s('contentLayer'));make.putReference(s('null'),ref);
  var using=new ActionDescriptor(),color=new ActionDescriptor(),rgb=new ActionDescriptor();
  rgb.putDouble(s('red'),32);rgb.putDouble(s('green'),140);rgb.putDouble(s('blue'),138);
  color.putObject(s('color'),s('RGBColor'),rgb);using.putObject(s('type'),s('solidColorLayer'),color);
  var shape=new ActionDescriptor();
  shape.putInteger(s('unitValueQuadVersion'),1);
  var values={left:100,top:90,right:440,bottom:300};
  for(var k in values)shape.putUnitDouble(s(k),s('pixelsUnit'),values[k]);
  using.putObject(s('shape'),s('rectangle'),shape);make.putObject(s('using'),s('contentLayer'),using);
  executeAction(s('make'),make,DialogModes.NO);app.bringToFront();return app.activeDocument.activeLayer.id;
})()
'@)
}else{
    $ids=Get-Content -Raw -LiteralPath $Record | ConvertFrom-Json
    if($Action -eq 'read'){
        $photoshop.DoJavaScript("var d=app.activeDocument;if(d.id!==$($ids.doc))throw Error('Different document');var b=d.activeLayer.bounds;[d.id,d.activeLayer.id,b[2].as('px')-b[0].as('px'),b[3].as('px')-b[1].as('px')].join(',')")
    }else{
        $photoshop.DoJavaScript("for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===$($ids.doc))app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===$($ids.previous))app.activeDocument=app.documents[i];")
    }
}
