#target photoshop
(function () {
    if (!app.documents.length) { alert('请先打开图片。'); return; }
    var source = app.activeDocument, result = null, units = app.preferences.rulerUnits;
    var dlg = new Window('dialog', 'RECAST · Photoshop 本地工具');
    dlg.alignChildren = 'fill';
    var modes = ['选区保护 · 仅保留当前图层选中部分', '主体抠图 · 透明图层', '主体与背景分层 · 背景保留原图', '导出透明 PNG · 选区或主体', '放大副本 · 2K', '放大副本 · 4K', '放大副本 · 8K', '导出选区轮廓 SVG', '前景色改色 · 选区或主体'];
    var menu = dlg.add('dropdownlist', undefined, modes); menu.selection = 0;
    var row = dlg.add('group'); row.alignment = 'right';
    row.add('button',undefined,'取消',{name:'cancel'});
    row.add('button',undefined,'执行',{name:'ok'});
    if (dlg.show() !== 1) return;
    var task = menu.selection.index;
    function selected(doc) { try { return doc.selection.bounds.length === 4; } catch (_) { return false; } }
    function output(ext) {
        var f = File.saveDialog('另存为 ' + ext, '*.' + ext);
        if (!f) return null;
        if (!new RegExp('\\.'+ext+'$', 'i').test(f.name)) f = File(f.fsName+'.'+ext);
        if (f.exists) throw Error('文件已存在，请换一个文件名。');
        return f;
    }
    function point(a) { return Number(a[0]).toFixed(3)+' '+Number(a[1]).toFixed(3); }
    function svg(doc, file) {
        doc.selection.makeWorkPath(1);
        var path = null, data = '';
        for (var k=0;k<doc.pathItems.length;k++) if(doc.pathItems[k].kind===PathKind.WORKPATH) path=doc.pathItems[k];
        if (!path) throw Error('无法建立轮廓路径。');
        for (var i=0;i<path.subPathItems.length;i++) {
            var pts=path.subPathItems[i].pathPoints;
            if (!pts.length) continue;
            data+='M'+point(pts[0].anchor);
            for(var j=0;j<pts.length;j++) {
                var a=pts[j], b=pts[(j+1)%pts.length];
                data+='C'+point(a.rightDirection)+' '+point(b.leftDirection)+' '+point(b.anchor);
            }
            data+='Z';
        }
        if (!data) throw Error('选区为空。');
        file.encoding='UTF8';
        if (!file.open('w')) throw Error('无法写入文件。');
        try { if(!file.write('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 '+doc.width.as('px')+' '+doc.height.as('px')+'"><path fill-rule="evenodd" d="'+data+'"/></svg>')) throw Error('写入失败。'); }
        finally { file.close(); }
    }
    try {
        app.preferences.rulerUnits=Units.PIXELS;
        if ((task===0 || task===7) && !selected(source)) throw Error('请先在 PS 创建选区。');
        var file=task===7?output('svg'):task===3?output('png'):null;
        if ((task===7 || task===3) && !file) return;
        var target=[2048,4096,8192][task-4], w=source.width.as('px'), h=source.height.as('px');
        if (target && Math.max(w,h)>=target) throw Error('原图已达到目标长边，无需放大。');
        var hadSelection=selected(source);
        result=source.duplicate('RECAST · '+modes[task].split(' · ')[0],false);
        app.activeDocument=result;
        if (target) {
            result.resizeImage(w>=h?UnitValue(target,'px'):null,h>w?UnitValue(target,'px'):null,null,ResampleMethod.BICUBICSMOOTHER);
            result=null; return;
        }
        if (hadSelection && !selected(result)) throw Error('副本未保留原选区，已取消。');
        if (!selected(result)) {
            var args=new ActionDescriptor();args.putBoolean(stringIDToTypeID('sampleAllLayers'),true);
            executeAction(stringIDToTypeID('autoCutout'),args,DialogModes.NO);
            if (!selected(result)) throw Error('未找到主体，请手动框选。');
        }
        if (task===7) { svg(result,file); return; }
        var layer;
        if (task===8) {
            layer=result.artLayers.add();layer.name='前景色 #'+app.foregroundColor.rgb.hexValue;
            result.selection.fill(app.foregroundColor);layer.blendMode=BlendMode.COLOR;
        } else {
            result.selection.copy(task!==0);
            executeAction(stringIDToTypeID('pasteInPlace'),undefined,DialogModes.NO);
            layer=result.activeLayer;layer.name=task===0?'选区内容':'主体';
        }
        result.selection.deselect();
        layer.move(result,ElementPlacement.PLACEATBEGINNING);
        if (task===0 || task===1 || task===3) {
            for(var n=1;n<result.layers.length;n++) result.layers[n].visible=false;
        }
        if(task===3) {
            if(result.mode!==DocumentMode.RGB) result.changeMode(ChangeMode.RGB);
            result.saveAs(file,new PNGSaveOptions(),true,Extension.LOWERCASE);return;
        }
        result=null;
    } catch(e) { alert('RECAST · '+e.message); }
    finally {
        try { if(result) result.close(SaveOptions.DONOTSAVECHANGES); }
        finally { app.preferences.rulerUnits=units; }
    }
}());
