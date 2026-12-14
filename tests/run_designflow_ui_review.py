"""Focused three-provider UI check on an unswitched desktop; no submissions/input."""
from pathlib import Path
import sys
import run_prompt_corner_review as fixture
import run_flowith_ui_review as flowith

ROOT=Path(__file__).resolve().parents[1]
fixture.OUT=ROOT/'test-results/designflow-03107/ui'
fixture.OUT.mkdir(parents=True,exist_ok=True)
fixture.AUDIT=r'''
        await Navigate("index.html");
        await Until("window.aiFillDesignFlow && aiFillDesignFlow.models().length===2 && document.getElementById('model').value==='gemini-nano-banana-2.1'");
        Check(desStateCalls>0,"API startup discovers DES without opening settings");
        await Assert("Array.from(document.getElementById('model').options).some(o=>o.value==='designflow:banana'&&!o.disabled&&o.textContent.includes('DES')) && Array.from(document.getElementById('model').options).some(o=>o.value==='designflow:matrix'&&o.disabled)","Shared model menu shows DES source and unavailable-spec reason");
        await Eval("document.getElementById('prompt').value='保留产品结构';window.originalEditor=document.getElementById('prompt');document.getElementById('model').value='designflow:banana';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");
        await Until("document.getElementById('model').value==='designflow:banana' && document.getElementById('count').value==='3'");
        await Assert("document.getElementById('resolution').value==='2K' && aiFillChannelBridge.settings().generationChannel==='designflow'","DES selected through real UI event restores its own size/count");
        await Eval("document.getElementById('count').value='4';document.getElementById('count').dispatchEvent(new Event('change',{bubbles:true}));");await Task.Delay(80);
        await Eval("document.getElementById('resolution').value='4K';document.getElementById('resolution').dispatchEvent(new Event('change',{bubbles:true}));");await Until("!document.getElementById('resolution').disabled && aiFillChannelBridge.settings().designflowSize==='4K'");
        await Eval("document.getElementById('model').value='flowith:matrix';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Until("document.getElementById('model').value==='flowith:matrix' && document.getElementById('count').value==='1'");
        await Eval("document.getElementById('model').value='gemini-nano-banana-2.1';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Until("document.getElementById('model').value==='gemini-nano-banana-2.1' && document.getElementById('count').value==='2'");
        await Assert("document.getElementById('resolution').value==='auto' && document.getElementById('prompt')===originalEditor && originalEditor.value==='保留产品结构'","DES → Flowith → API keeps API defaults and the actual draft editor");
        await Eval("document.getElementById('model').value='designflow:banana';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Until("document.getElementById('count').value==='4' && document.getElementById('resolution').value==='4K'");
        await Assert("aiFillChannelBridge.settings().imageModel==='gemini-nano-banana-2.1'","Returning to DES restores saved provider settings without overwriting API model");
        await Eval("document.getElementById('model').add(new Option('DES failed','designflow:fail'));document.getElementById('model').value='designflow:fail';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Until("document.getElementById('status').textContent.includes('测试路由失败')");
        await Assert("document.getElementById('model').value==='designflow:banana' && !document.getElementById('model').disabled","Failed DES routing rolls back and unlocks");
        web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"生成中\",\"stage\":\"generate\",\"busy\":true,\"pending\":0}");await Until("document.getElementById('model').disabled");
        int before=selectCalls.Count;
        await Eval("document.getElementById('model').value='gemini-nano-banana-2.1';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Task.Delay(70);
        Check(selectCalls.Count==before,"Busy route never calls host");
        web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"就绪\",\"busy\":false,\"pending\":0}");await Until("!document.getElementById('model').disabled");
        await Assert("document.getElementById('cancel').hidden && !document.getElementById('generate').hidden && getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='14px'","Terminal controls and accepted input corners preserved");
        await Eval("document.getElementById('settings-open').click();window.recheck=false;aiFillDesignFlow.check().then(()=>recheck=true);");await Until("window.recheck");
        await Assert("document.getElementById('des-state').textContent.includes('mock DES') && document.querySelectorAll('#model').length===1","Connection is visible without a second model selector");
        await Capture("des-settings");
        Check(loginCalls==0 && generateCalls==0,"No generation or login during UI checks");
        await Assert("uiErrors.length===0","No three-provider page errors");
        await Navigate("chat.html");await Until("!!document.getElementById('designflow-toggle')");
        await Assert("document.getElementById('designflow-toggle').textContent.includes('画布')","Chat retains conversation and adds an explicit canvas entry");
        // Independent official page: do not open a canvas or execute page actions.
        web.CoreWebView2.WebMessageReceived-=Message;
        web.CoreWebView2.Settings.IsWebMessageEnabled=false;
        web.CoreWebView2.Settings.AreHostObjectsAllowed=false;
        web.Source=new Uri("http://127.0.0.1:17372/local");
        await Task.Delay(6500);
        string page=await Eval("JSON.stringify({url:location.href,title:document.title,body:document.body.innerText.slice(0,6000)})");
        File.WriteAllText(Path.Combine(root,"test-results","ios-preview","des-official-page.json"),page);
        Check(await Eval("location.origin==='http://127.0.0.1:17372' && document.querySelectorAll('canvas,button,input').length>0 && !document.body.innerText.includes('invalid local session')")=="true","Official local page loads in isolated WebView without copying credentials");
        await Capture("des-official-page");
        var nativeProfile=Path.Combine(root,"test-results","ios-preview","des-native-profile");Directory.CreateDirectory(nativeProfile);
        using(var chat=new CodexChatWindow(nativeProfile,delegate(ChatPromptTransfer transfer){})){
            var handle=chat.Handle;chat.PerformLayout();int originalWidth=chat.Width;
            var toggle=typeof(CodexChatWindow).GetMethod("ToggleDesignFlow",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            var splitField=typeof(CodexChatWindow).GetField("designflowSplit",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            var canvasField=typeof(CodexChatWindow).GetField("designflowWeb",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            await (Task<object>)toggle.Invoke(chat,null);
            var split=(SplitContainer)splitField.GetValue(chat);var canvas=(WebView2)canvasField.GetValue(chat);
            Check(!split.Panel2Collapsed && canvas.CoreWebView2!=null && !canvas.CoreWebView2.Settings.IsWebMessageEnabled && !canvas.CoreWebView2.Settings.AreHostObjectsAllowed,"Real native split opens official page without privileged bridge");
            await (Task<object>)toggle.Invoke(chat,null);
            Check(split.Panel2Collapsed && chat.Width==originalWidth,"Native canvas toggle restores chat width");
            chat.Width=480;chat.PerformLayout();await (Task<object>)toggle.Invoke(chat,null);await (Task<object>)toggle.Invoke(chat,null);
            Check(split.Panel2Collapsed && chat.Width==480,"Repeated opening on narrow window has valid split minima and closes cleanly");
        }
    }
}
'''

def transform(source):
    source=flowith.transform(source)
    source=source.replace('int flowithStateCalls,loginCalls,generateCalls;', 'int flowithStateCalls,loginCalls,generateCalls,desStateCalls;')
    source=source.replace('{"flowithSize","1k"}', '{"flowithSize","1k"},{"designflowCount","3"},{"designflowSize","2K"},{"designflowModel","banana"}')
    source=source.replace('flowithSaved=FlowithCowork.SelectModel(flowithSaved,channel,model,Json.Str(d,"count"),', 'flowithSaved=channel=="designflow"?DesignFlow.SelectModel(flowithSaved,model,Json.Str(d,"count"),DesState()):FlowithCowork.SelectModel(flowithSaved,channel,model,Json.Str(d,"count"),')
    source=source.replace('flowithSaved[Json.Str(d,"channel")=="flowith"?"flowithCount":"apiCount"]','flowithSaved[Json.Str(d,"channel","api")+"Count"]')
    source=source.replace('    async void Message(',r'''
    DesignFlowState DesState(){return new DesignFlowState{available=true,message="mock DES connected",endpoint="http://127.0.0.1:17372",models=new[]{new DesignFlowModel{id="banana",title="Banana 2",supported=true,capabilities=new FlowithModelInfo{id="banana",supportedAspectRatios=new[]{"1:1","3:2"},supportedImageSizes=new[]{"1K","2K","4K"}}},new DesignFlowModel{id="matrix",title="Matrix",supported=false,reason="No exact sizing table",capabilities=new FlowithModelInfo{id="matrix"}}},canvases=new object[]{new{online=true,title="Mock canvas",target=new{canvasId="mock-canvas"}}}};}
    async void Message(''')
    return source.replace('        if(command=="cancel")stopRequests++;',r'''
        if(command=="designflow-state"){desStateCalls++;value=DesState();}
        if(command=="designflow-settings"){var d=(System.Collections.Generic.Dictionary<string,object>)msg["data"];foreach(var kv in d)flowithSaved[kv.Key]=kv.Value;value=flowithSaved;}
        if(command=="cancel")stopRequests++;''')

if __name__=='__main__':fixture.run('designflow-ui',Path(sys.argv[1]).resolve() if len(sys.argv)>1 else ROOT/'dist/AI-Fill',transform)
