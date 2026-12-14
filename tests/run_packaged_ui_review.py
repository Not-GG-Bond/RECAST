"""Run the production entry points from the release ZIP on a private desktop."""
from pathlib import Path
import json
import re
import sys
import uuid
import zipfile

import run_window_drag_review as window_drag

fixture = window_drag.fixture
ROOT = fixture.ROOT
VERSION = re.search(r'Version\s*=\s*"([^"]+)"', (ROOT / 'host/BuildInfo.cs').read_text('utf-8'))[1]

VERIFY = r'''
        await Assert("document.querySelector('meta[name=ai-fill-release]')?.content==='RELEASE' && getComputedStyle(document.documentElement).getPropertyValue('--ai-fill-taskbar-style').trim()==='current'","Official page loaded the candidate taskbar stylesheet");
        await Assert("window.aiFillChannelPicker && document.querySelector('#channel-model-trigger') && getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='14px'","New model picker and input styling are active");
        await Assert("!Array.from(document.scripts).some(s=>s.src.includes('/review-'))","No preview-only scripts were loaded");
        ClientSize=new Size(414,216);
        await Eval(@"(async()=>{const data=new DataTransfer();for(let i=0;i<2;i++){const canvas=document.createElement('canvas');canvas.width=120;canvas.height=80;const context=canvas.getContext('2d');context.fillStyle=['#52697d','#927c54'][i];context.fillRect(0,0,120,80);context.fillStyle='#d5d3c9';context.fillRect(26,14,66,46);data.items.add(new File([await new Promise(resolve=>canvas.toBlob(resolve))],'参考图'+(i+1)+'.png',{type:'image/png'}));}document.dispatchEvent(new DragEvent('drop',{dataTransfer:data,bubbles:true,cancelable:true}));})()");
        await Until("document.querySelectorAll('.reference-card').length===2");
        await Eval("document.documentElement.dataset.theme='light';document.getElementById('prompt').value='让窗边的光线更柔和，保留产品的结构与细节。';document.getElementById('count').value='1';document.getElementById('count').dispatchEvent(new Event('change',{bubbles:true}));document.getElementById('resolution').value='2K';window.aiFillLayout.sync();document.activeElement.blur();");
        web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"已就绪\",\"busy\":false,\"pending\":0}");
        await Task.Delay(100);ClientSize=new Size(414,216);await Until("innerWidth===414 && innerHeight===216");
        await Assert("document.querySelector('.composer-model-group #channel-model-trigger') && document.querySelector('.composer-model-group #composer-quantity').textContent.trim()==='1 张' && document.querySelector('.composer-references #skills-open') && [...document.querySelectorAll('.composer-task-tools button')].map(button=>button.id).join(',')==='chat-open,properties-open,composer-outpaint' && document.querySelector('.composer-preference').textContent==='2K · 自动比例'","Released layout matches the approved control groups");
        await Capture("taskbar-reference-layout");
        foreach(int width in new[]{560,414}) {
          ClientSize=new Size(width,216);await Task.Delay(100);
          await Eval("document.documentElement.dataset.theme='dark'");
          await Mouse("#channel-model-trigger",true);await Until("!document.querySelector('#channel-model-menu').hidden");await Task.Delay(160);
          var rows=await Eval("Array.from(document.querySelectorAll('.channel-model-option'),r=>[r.closest('[data-channel]').dataset.channel,r.dataset.model,r.querySelector('.channel-option-text>span').textContent,r.querySelector('.model-logo').dataset.modelBrand])");
          Check(rows==CATALOGUE_EXPECTED,"Every channel, model ID, label, logo and order agrees with the preview catalogue");
          await Assert("(()=>{const list=document.querySelector('#channel-model-list').getBoundingClientRect(),row=document.querySelector('.channel-model-option[aria-selected=true]').getBoundingClientRect(),menu=document.querySelector('#channel-model-menu').getBoundingClientRect();return row.top>=list.top-1 && row.bottom<=list.bottom+1 && menu.left>=0 && menu.right<=innerWidth && menu.top>=0 && menu.bottom<=innerHeight && getComputedStyle(document.querySelector('#channel-model-list')).gridTemplateColumns.split(' ').length===2})()","Selected model is fully visible and picker fits both full and narrow widths");
          await Capture("model-picker-"+width);
          await Key("Escape","Escape",27);
        }
        await Mouse("#channel-model-trigger",true);
        await Eval("(()=>{const search=document.getElementById('channel-model-search');search.focus();search.value='即梦';search.dispatchEvent(new Event('input',{bubbles:true}));})()");
        await Assert("Array.from(document.querySelectorAll('#channel-heading-cloud+.channel-group-items .channel-model-option')).map(r=>r.querySelector('.channel-option-text>span').textContent).join('|')==='即梦 5.0 Pro|即梦 5.5' && Array.from(document.querySelectorAll('#channel-heading-cloud+.channel-group-items .model-logo')).every(l=>l.dataset.modelBrand==='jimeng')","Cloud Dreamina models have the approved names and Dreamina logos");
        await Capture("model-picker-dreamina-search");
        await Key("Escape","Escape",27);
        await Assert("document.querySelector('#channel-model-menu').hidden","Escape closes the picker");
        ClientSize=new Size(414,216);
        await Mouse("#composer-quantity",true);await Until("!document.getElementById('taskbar-quantity-panel').hidden");
        await Capture("quantity-and-size");
        await Mouse("#resolution",true);await Until("!document.querySelector('#liquid-select-menu').hidden");
        await Assert("document.querySelector('#liquid-select-menu').getBoundingClientRect().width<=208","Size popup remains compact");
        await Key("Escape","Escape",27);
        await Assert("!window.aiFillSelects.isOpen() && !document.getElementById('taskbar-quantity-panel').hidden","Escape closes the size list before the parent panel");
        await Key("Escape","Escape",27);
        await Assert("document.getElementById('taskbar-quantity-panel').hidden && document.activeElement.id==='composer-quantity'","Second Escape closes settings for this generation and restores focus");
        await Mouse("#composer-quantity",true);await Mouse(".composer-counts button[value='2']",true);
        await Assert("document.getElementById('count').value==='2' && document.getElementById('composer-quantity').textContent.trim()==='2 张'","Count uses the original input and updates the grouped display");
        await Mouse("#resolution",true);await Mouse("#liquid-option-2",true);
        await Until("!document.getElementById('resolution').disabled");
        Check(resolution=="4K" && resolutionWrites==1,"Size still reaches the production preference route");
        await Mouse("#composer-outpaint",true);
        await Until("!document.getElementById('composer-outpaint').disabled");
        Check(skillRequest!=null && Json.Bool(skillRequest,"smartOutpaint") && Json.Str(skillRequest,"count")=="3","Expanded shortcut uses the existing three-image smart outpaint request");
        await Assert("document.getElementById('count').value==='2' && document.getElementById('prompt').value==='让窗边的光线更柔和，保留产品的结构与细节。' && document.querySelectorAll('.reference-card').length===2","Smart outpaint preserves the ordinary draft and references");
        ClientSize=new Size(460,170);await Until("innerHeight===170");
        await Assert("(()=>{const field=document.querySelector('.composer-editor').getBoundingClientRect(),tools=document.querySelector('.composer-send-tools').getBoundingClientRect(),row=document.querySelector('.composer-controls');return tools.top>=field.top && tools.bottom<=field.bottom && tools.right<=field.right && row.scrollWidth<=row.clientWidth})()","Editor tools remain inside the field at the minimum host size");
        await Capture("taskbar-minimum");
        await Mouse("#settings-open",true);await Until("!document.getElementById('settings').hidden");
        ClientSize=new Size(860,760);await Capture("settings-from-taskbar");
        await Eval("document.getElementById('settings-tab-1').click()");
        await Mouse("#output-directory-choose",true);
        await Assert("document.querySelector('.path-dialog').open && document.querySelector('.path-dialog h2').textContent==='结果保存目录'","Result directory opens the plugin dialog");
        await Capture("settings-directory-dialog");
        await Eval("document.getElementById('path-dialog-input').value='D:/AI Fill Results';document.querySelector('.path-dialog form').requestSubmit()");
        await Until("!document.querySelector('.path-dialog').open");
        await Assert("document.getElementById('outputDirectory').value==='D:/AI Fill Results'","Applying the directory updates the settings draft");
        await Mouse("#settings-close",true);await Until("document.getElementById('settings').hidden");
        await Mouse("#properties-open",true);Check(propertiesRequests==1,"Properties button sends the original panel command");
        ClientSize=new Size(460,40);web.CoreWebView2.PostWebMessageAsJson("{\"taskbarResting\":true}");
        await Until("window.aiFillResting.active()");await Capture("taskbar-collapsed");
        ClientSize=new Size(460,216);web.CoreWebView2.PostWebMessageAsJson("{\"taskbarResting\":false}");
        await Until("!window.aiFillResting.active()");
        await Assert("document.querySelector('.composer-editor #prompt') && document.querySelector('.composer-controls #generate')","Restore returns the same controls to the approved expanded groups");
        ClientSize=new Size(860,720);await Navigate("chat.html");
        await Until("document.querySelector('meta[name=ai-fill-release]')?.content==='RELEASE' && typeof window.aiFillMotion?.animate==='function'");
        await Assert("uiErrors.length===0 && skillRequest===undefined","Chat page initialized without script errors");
        await Capture("chat");
        await Mouse("#effort-toggle",true);await Until("!document.getElementById('effort-panel').hidden");
        await Capture("chat-reasoning");
        await Mouse("#model",true);await Until("window.aiFillSelects.isOpen()");
        await Capture("chat-reasoning-model");
        await Key("Escape","Escape",27);await Key("Escape","Escape",27);
        await Eval("document.getElementById('connection-toggle').click()");
        await Mouse("#choose-path",true);
        await Assert("document.querySelector('.path-dialog').open && document.querySelector('.path-dialog h2').textContent==='Codex 程序路径'","Codex path opens the plugin dialog first");
        await Capture("chat-codex-path");
        await Key("Escape","Escape",27);
        await Assert("!document.querySelector('.path-dialog').open && uiErrors.length===0","Esc closes only the path dialog");
'''


def preview_catalogue():
    source = ROOT / 'build/direction-r1/app/web/catalogue.js'
    script = source.read_text('utf-8').strip()
    return json.loads(script.removeprefix('const reviewCatalogue=').removesuffix(';'))


def mock_catalogue(source, catalogue):
    cloud = [dict(id=m['id'], label=m['title'], protocol='gemini' if m['brand']=='gemini' else 'openai')
             for m in catalogue if m['channel']=='api']
    flowith = [dict(id=m['id'], title=m['title'], **m['capabilities'])
               for m in catalogue if m['channel']=='flowith']
    designflow = [m for m in catalogue if m['channel'] in ('dreamina','libtv')]
    literal = lambda data: json.dumps(json.dumps(data, ensure_ascii=False), ensure_ascii=False)
    result = window_drag.mock_drag(source)
    result = result.replace('models=ModelCatalog.Presets', 'models=Json.Array(Json.Object('+literal({'models':cloud})+'),"models")')
    # Use the same local/API selections and saved model names as the user-facing preview fixture.
    result = result.replace('if(command=="ui-taskbar")', '''
        if(command=="flowith-state")value=Json.Object(FLOWITH);
        if(command=="designflow-state")value=Json.Object(DESIGNFLOW);
        if(command=="ui-taskbar")'''.replace('FLOWITH',literal({'available':True,'authenticated':True,'models':flowith}))
                                      .replace('DESIGNFLOW',literal({'available':True,'version':'0.7.23','models':designflow,'providers':{'dreamina':{'connected':True},'libtv':{'connected':False}}})))
    return result

if __name__ == '__main__':
    package = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / f'dist/AI-Fill-{VERSION}-Windows-x64.zip'
    fixture.OUT = ROOT / 'test-results' / ('packaged-ui-' + uuid.uuid4().hex[:8])
    fixture.OUT.mkdir(parents=True)
    with zipfile.ZipFile(package) as archive:
        for entry in archive.infolist():
            name = Path(entry.filename)
            if name.is_absolute() or '..' in name.parts or name.parts[0] != 'AI-Fill':
                raise ValueError('Unexpected release ZIP path')
        archive.extractall(fixture.OUT)
    source = window_drag.PLUGIN
    end = source.rindex('    }')
    catalogue = preview_catalogue()
    expected = [[channel if channel!='api' else 'cloud',prefix+m['id'],m['title'],m['brand']]
                for channel,prefix in [('dreamina','designflow:'),('libtv','designflow:'),('api',''),('flowith','flowith:')]
                for m in catalogue if m['channel']==channel]
    literal = json.dumps(json.dumps(expected, ensure_ascii=False, separators=(',',':')), ensure_ascii=False)
    check = VERIFY.replace('RELEASE', VERSION).replace(' && skillRequest===undefined', '').replace('CATALOGUE_EXPECTED',literal)
    fixture.AUDIT = source[:end] + check + source[end:] + window_drag.GESTURE
    fixture.run('official-zip', fixture.OUT / 'AI-Fill', lambda source: mock_catalogue(source, catalogue))
