"""Read-only catalogue snapshot + candidate owned surfaces on an unswitched desktop.
No Photoshop, live chat, clipboard or generation. Official DES content is read-only.
"""
from pathlib import Path
import re
import run_prompt_corner_review as fixture
import run_ios27_refinement_review as refinement
ROOT=Path(__file__).resolve().parents[1]
APP=ROOT/'build/ios27-review/app'
fixture.OUT=ROOT/'test-results/ios27-refinement-r1/surfaces'
fixture.OUT.mkdir(parents=True,exist_ok=True)
AUDIT=r'''
        await Navigate("index.html");ClientSize=new Size(680,246);
        await Until("window.aiFillDesignFlow?.models().length===18 && !document.getElementById('model').disabled");
        await Assert("document.querySelectorAll('#model option').length>18 && !Array.from(document.querySelectorAll('#model option')).some(o=>!o.value.startsWith('flowith:')&&!o.value.startsWith('designflow:'))","Actual catalogue has only DES routes and independent Flowith, no old API entry");
        await Capture("real-model-closed");ClientSize=new Size(680,820);await Eval("aiFillChannelPicker.open()");await Task.Delay(70);await Capture("real-model-selected-group");await Eval("document.getElementById('channel-model-list').scrollTop=0");await Capture("real-model-grouped");
        await Assert("document.getElementById('channel-heading-dreamina').textContent.includes('已连接') && document.getElementById('channel-heading-libtv').textContent.includes('未连接') && !document.querySelector('.channel-model-list').textContent.includes('Second model')","Real provider status and model names, no demonstration models");
        await Eval("aiFillChannelPicker.close()");ClientSize=new Size(460,246);await Eval("aiFillChannelPicker.open()");
        await Until("(()=>{const v=document.getElementById('channel-model-list').getBoundingClientRect(),r=document.querySelector('[role=option][aria-selected=true]').getBoundingClientRect();return r.top>=v.top&&r.bottom<=v.bottom})()");await Capture("real-model-narrow");
        await Eval("aiFillChannelPicker.close();window.savedDraft=document.getElementById('prompt');savedDraft.value='保留当前草稿';document.getElementById('model').value='flowith:'+window.liveFlow.models[0].id;document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}))");
        await Until("aiFillChannelBridge.settings().generationChannel==='flowith' && !document.getElementById('model').disabled");
        await Assert("document.querySelector('.channel-tag').textContent==='Flowith' && document.getElementById('count').value==='1'","Independent Flowith route and saved count shown together");
        await Eval("document.getElementById('model').value='designflow:'+window.liveDes.models[0].id;document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}))");
        await Until("aiFillChannelBridge.settings().generationChannel==='designflow' && !document.getElementById('model').disabled");
        await Assert("document.querySelector('.channel-tag').textContent==='DES' && document.getElementById('count').value==='3' && document.getElementById('prompt')===savedDraft && savedDraft.value==='保留当前草稿'","Return to DES preserves count, route and the original draft node");
        await Eval("document.getElementById('model').add(new Option('Unavailable','designflow:missing'));document.getElementById('model').value='designflow:missing';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}))");await Until("!document.getElementById('model').disabled");
        await Assert("document.getElementById('model').value==='designflow:'+window.liveDes.models[0].id && document.querySelector('.channel-tag').textContent==='DES'","Rejected route rolls back both channel and model");
        web.CoreWebView2.PostWebMessageAsJson("{\"busy\":true,\"status\":\"测试忙碌\",\"stage\":\"generate\",\"pending\":0}");await Until("document.getElementById('model').disabled");
        int routesBefore=selectCalls.Count;await Eval("document.getElementById('channel-model-trigger').click()");
        Check(selectCalls.Count==routesBefore,"Busy selection sends no route request");
        web.CoreWebView2.PostWebMessageAsJson("{\"busy\":false,\"status\":\"就绪\",\"pending\":0}");await Until("!document.getElementById('model').disabled");
        await Assert("uiErrors.length===0","Real catalogue page has no script errors");
        await Navigate("properties/index.html");ClientSize=new Size(340,740);await Until("!document.getElementById('properties').hidden && document.getElementById('selected-image').naturalWidth>0");
        foreach(string selectedTheme in new[]{"dark","light"}){
          await Eval("document.documentElement.className=document.body.className='ios theme-"+selectedTheme+"'");await Capture("properties-"+selectedTheme);
          await Assert("(()=>{const a=document.getElementById('variant-1').getBoundingClientRect(),b=document.getElementById('variant-2').getBoundingClientRect(),c=document.getElementById('variant-3').getBoundingClientRect();return Math.abs(a.top-b.top)<2&&c.top>a.bottom&&getComputedStyle(document.getElementById('selected-image')).objectFit==='contain'})()","Complete preview and two-by-two variations retained: "+selectedTheme);
        }
        await Eval("document.getElementById('variant-4').click()");await Assert("document.getElementById('variant-4').classList.contains('selected') && !document.getElementById('variant-mark-4').hidden","Properties layout fixture switches stable slot 4");
        string png;using(var image=new Bitmap(720,480))using(var g=Graphics.FromImage(image))using(var stream=new MemoryStream()){
          g.Clear(Color.FromArgb(195,200,190));g.FillRectangle(Brushes.Gray,100,200,510,180);g.FillEllipse(Brushes.WhiteSmoke,100,150,510,100);image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);png="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());
        }
        foreach(string selectedTheme in new[]{"dark","light"})using(var preview=new ImagePreviewWindow("fixture",png,selectedTheme)){
          preview.StartPosition=FormStartPosition.Manual;preview.Location=new Point(-20000,-20000);preview.Show();preview.ClientSize=new Size(760,560);await Task.Delay(80);
          using(var bitmap=new Bitmap(preview.Width,preview.Height)){preview.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(Path.Combine(root,"test-results","ios-preview","native-preview-"+selectedTheme+".png"));}
          var toolbar=preview.Controls.OfType<FlowLayoutPanel>().Single();var buttons=toolbar.Controls.OfType<PreviewButton>().ToArray();
          Check(buttons.Length==4 && buttons.All(b=>b.Height==32 && b.AccessibleName.Length>0),"Native preview controls share sizes and accessible names: "+selectedTheme);
          buttons[3].PerformClick();buttons[2].PerformClick();preview.ClientSize=new Size(420,300);preview.PerformLayout();
          Check(toolbar.Controls.Cast<Control>().All(c=>c.Right<=toolbar.ClientSize.Width),"Native preview narrow toolbar fits: "+selectedTheme);preview.Close();
        }
        string profile=Path.Combine(root,"test-results","ios-preview","native-split-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(profile);
        using(var chat=new CodexChatWindow(profile,delegate(ChatPromptTransfer transfer){})){
          var handle=chat.Handle;chat.PerformLayout();int width=chat.Width;
          var toggle=typeof(CodexChatWindow).GetMethod("ToggleDesignFlow",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
          var split=(SplitContainer)typeof(CodexChatWindow).GetField("designflowSplit",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(chat);
          for(int i=0;i<3;i++){
            await (Task<object>)toggle.Invoke(chat,null);
            Check(!split.Panel2Collapsed,"Owned native DES split opens: "+i);
            if(i==0){
              // Show only the owned split in a fixture form, never the chat Form
              // whose Load handler would connect to the real Codex server.
              using(var shell=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-18000,-18000),ClientSize=new Size(chat.ClientSize.Width,chat.ClientSize.Height),Text="AI Fill · DES 容器（隔离夹具）"}){
                shell.Controls.Add(split);shell.Show();await Task.Delay(120);
                using(var bitmap=new Bitmap(shell.Width,shell.Height)){shell.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(Path.Combine(root,"test-results","ios-preview","native-split-container.png"));}
                chat.Controls.Add(split);shell.Close();
              }
            }
            await (Task<object>)toggle.Invoke(chat,null);Check(split.Panel2Collapsed&&chat.Width==width,"Owned native DES split restores geometry: "+i);
          }
          var chatWeb=(WebView2)typeof(CodexChatWindow).GetField("web",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(chat);
          Check(chatWeb.CoreWebView2==null && !(bool)typeof(CodexChatWindow).GetField("ready",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(chat),"Native container fixture never initialized the chat page or Codex bridge");
        }
        Check(generateCalls==0&&loginCalls==0,"No generation/login requests in isolated owned-surface checks");
    }
}
'''
def transform(source):
    source=refinement.transform(source)
    des=(ROOT/'test-results/ios27-refinement-r1/backend/real-des-catalog.json').read_text('utf-8')
    flow=(ROOT/'test-results/ios27-refinement-r1/backend/real-flowith-catalog.json').read_text('utf-8')
    import json
    first=json.loads(des)['models'][0]['id']
    source=re.sub(r'    DesignFlowState DesState\(\).*?\n',lambda _: '    DesignFlowState DesState(){return Json.Serializer().Deserialize<DesignFlowState>(@"'+des.replace('"','""')+'");}\n',source)
    source=re.sub(r'        if\(command=="flowith-state"\).*?\n',lambda _: '        if(command=="flowith-state"){flowithStateCalls++;value=Json.Object(@"'+flow.replace('"','""')+'");}\n',source)
    source=source.replace('{"designflowModel","banana"}', '{"desApiMigration","v1"},{"designflowModel","'+first+'"}')
    source=re.sub(r'        if\(command=="select-model"\).*?\n',r'''        if(command=="select-model"){
          var d=(System.Collections.Generic.Dictionary<string,object>)msg["data"];string channel=Json.Str(d,"channel"),model=Json.Str(d,"model");selectCalls.Add(channel+":"+model);
          try{var flowModels=Json.Serializer().Deserialize<FlowithState>(File.ReadAllText(Path.Combine(root,"..","..","..","test-results","ios27-refinement-r1","backend","real-flowith-catalog.json"))).models;flowithSaved=channel=="designflow"?DesignFlow.SelectModel(flowithSaved,model,Json.Str(d,"count"),DesState()):FlowithCowork.SelectModel(flowithSaved,channel,model,Json.Str(d,"count"),flowModels);value=flowithSaved;}
          catch(Exception ex){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=false,error=ex.Message}));return;}
        }
''',source)
    # Expose only the already-sanitized read-only catalogue to this fixture page.
    source=source.replace('await Task.Delay(180);}', 'await Task.Delay(180);await Eval("window.liveDes="+Json.Encode(DesState())+";window.liveFlow="+File.ReadAllText(Path.Combine(root,"..","..","..","test-results","ios27-refinement-r1","backend","real-flowith-catalog.json"))+";");}')
    return source
if __name__=='__main__':
    import sys
    if len(sys.argv)>1 and sys.argv[1]=='properties':
        AUDIT=AUDIT[AUDIT.index('        await Navigate("properties/index.html");'):AUDIT.index('        string png;')]+'''
        await Assert("Array.from(document.querySelectorAll('.spark img,.empty-spark img')).every(e=>e.naturalWidth>0)","Original property symbols load from packaged SVGs");
    }
}
'''
        fixture.AUDIT=AUDIT
        fixture.run('properties-symbols',APP,transform)
        raise SystemExit(0)
    fixture.AUDIT=AUDIT
    fixture.run('owned-surfaces',APP,transform)
