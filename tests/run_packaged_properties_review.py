"""Render the exact CCX scripts in an isolated WebView; never connect to Photoshop."""
from pathlib import Path
import sys, zipfile
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'test-results/acceptance-20261201-163926'))
import followup_catalogue as c
f=c.fixture
f.OUT=ROOT/'test-results/interactions-118/properties'
f.OUT.mkdir(parents=True,exist_ok=True)
f.AUDIT=r'''
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(@"
          window.panelTest={selections:[],requests:[]};
          window.require=name=>{
            if(name==='photoshop')return {action:{addNotificationListener(){}}};
            if(name==='uxp')return {entrypoints:{setup:x=>panelTest.panel=x.panels['recast-properties']}};
            if(name==='./controller.js')return class {constructor(deps){panelTest.render=deps.render;}refresh(){}invalidate(){}select(id){panelTest.selections.push(id);}};
            throw Error('Unexpected module '+name);
          };
          window.fetch=async(url,opts)=>{panelTest.requests.push(url);return {ok:true,json:async()=>url.endsWith('/v1/health')?{ok:true,uiAppearance:'ios',uiTheme:'dark',activity:{}}:{ok:true,value:{image:panelTest.image,width:720,height:480}}};};
        ");
        ClientSize=new Size(340,740);await Navigate("properties/index.html");
        await Until("window.panelTest?.panel");
        await Eval(@"(()=>{const c=document.createElement('canvas');c.width=720;c.height=480;const g=c.getContext('2d');g.fillStyle='#d5d8d5';g.fillRect(0,0,720,480);g.fillStyle='#979d99';g.fillRect(70,250,570,120);g.fillStyle='#f4f5f4';g.beginPath();g.ellipse(355,247,240,65,0,0,Math.PI*2);g.fill();panelTest.image=c.toDataURL();panelTest.panel.show();})()");
        foreach(string selectedTheme in new[]{"light","dark"}){
          await Eval("panelTest.render({matched:false,hint:'选择一个 AI Fill 生成图层查看方案',uiTheme:'"+selectedTheme+"'});");
          await Assert("!document.getElementById('empty').hidden && document.getElementById('properties').hidden","Actual CCX renders its empty state");await Capture("properties-empty-"+selectedTheme);
          await Eval("panelTest.view={matched:true,total:1,canSelect:true,layerName:'AI Fill · 测试结果',uiTheme:'"+selectedTheme+"',items:[{id:'result-1',number:1,label:'方案 1',selected:true,thumbnail:panelTest.image}]};panelTest.render(panelTest.view)");
          await Until("document.getElementById('selected-image').naturalWidth===720");
          await Assert("!document.getElementById('variant-1').hidden && document.getElementById('variant-2').hidden && getComputedStyle(document.getElementById('selected-image')).objectFit==='contain'","Actual CCX single result uses the full uncropped preview");await Capture("properties-single-"+selectedTheme);
          await Eval("panelTest.view={...panelTest.view,total:4,items:[1,2,3,4].map(n=>({id:'result-'+n,number:n,label:'方案 '+n,selected:n===1,thumbnail:panelTest.image}))};panelTest.render(panelTest.view)");
          await Assert("(()=>{const a=document.getElementById('variant-1').getBoundingClientRect(),b=document.getElementById('variant-2').getBoundingClientRect(),c=document.getElementById('variant-3').getBoundingClientRect();return Math.abs(a.top-b.top)<2&&Math.abs(c.top-a.top)<2 && c.left>=b.right})()","Actual CCX keeps a single horizontal candidate strip");await Capture("properties-multi-"+selectedTheme);
          await Eval("document.getElementById('preview-open').dispatchEvent(new MouseEvent('dblclick',{bubbles:true}))");
          await Until("!document.getElementById('full-image').hidden && document.getElementById('full-image').naturalWidth===720");
          await Assert("!document.getElementById('full-preview').hidden && document.getElementById('preview-dimensions').textContent==='720 × 480'","Actual CCX full preview opens through the production request path");await Capture("properties-full-"+selectedTheme);
          await Eval("document.getElementById('full-preview').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true,cancelable:true}))");
          await Assert("document.getElementById('full-preview').hidden && document.activeElement.id==='preview-open'","Full preview Escape returns focus to its original entry");
        }
        await Eval("document.getElementById('variant-4').click()");
        await Assert("panelTest.selections.join(',')==='result-4' && uiErrors.length===0","Production candidate event and panel scripts execute without page errors");
        await Eval("panelTest.panel.hide()");
        Console.WriteLine("SCOPE: exact packaged CCX HTML/CSS/panel.js with isolated require/controller/fetch; not Photoshop UXP or live result switching.");
    }
''' + c.packaged.window_drag.GESTURE
if __name__=='__main__':
    app=Path(sys.argv[1]).resolve()
    with zipfile.ZipFile(app/'RECAST-Properties.ccx') as z:z.extractall(app/'web/properties')
    f.run('packaged-properties',app,c.bridge)
