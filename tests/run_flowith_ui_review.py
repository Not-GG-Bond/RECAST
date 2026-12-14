"""Isolated unified-model routing check. No real generation or account access."""
from pathlib import Path
import sys
import run_prompt_corner_review as fixture
ROOT=Path(__file__).resolve().parents[1]
fixture.OUT=ROOT/'test-results/flowith-ui-routing'
fixture.OUT.mkdir(parents=True,exist_ok=True)
fixture.AUDIT=r'''
        await Navigate("index.html");await Until("window.aiFillFlowith && window.aiFillChannelBridge && aiFillFlowith.models().length===2 && document.getElementById('model').value==='gemini-nano-banana-2.1'");
        Check(flowithStateCalls>0,"API startup automatically reads Flowith state without opening settings");
        await Assert("Array.from(document.getElementById('model').options).some(o=>o.value==='flowith:matrix'&&o.textContent==='Banana 2 · Flowith')","Flowith entries carry their source in the existing model menu");
        await Assert("!document.getElementById('flowith-model') && document.querySelectorAll('#model').length===1 && !document.getElementById('settings-open').disabled","There is one shared model selector, with no second Flowith model picker");
        Check(flowithSaved!=null && !flowithSaved.ContainsKey("flowithCanvas"),"Read-only startup does not persist a fixed canvas binding");
        await Eval("document.getElementById('count').value='2';document.getElementById('count').dispatchEvent(new Event('change',{bubbles:true}));");await Task.Delay(60);
        await Eval("document.getElementById('model').value='flowith:matrix';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Until("document.getElementById('model').value==='flowith:matrix' && document.getElementById('count').value==='1'");
        Check(selectCalls.SequenceEqual(new[]{"flowith:matrix"}),"Selecting a Flowith entry routes its provider model through select-model");
        await Assert("document.getElementById('resolution').value==='1k'","Flowith selection restores its own default quantity and output size");
        await Eval("window.aspectDone=false;aiFillChannelBridge.request('flowith-settings',{flowithAspect:'3:2',flowithSize:'4k'}).then(s=>{aiFillChannelBridge.acceptSettings(s);aspectDone=true;});");await Until("window.aspectDone");
        await Assert("Array.from(document.getElementById('resolution').options).map(o=>o.value).join(',')==='4k'","A selected aspect exposes only the size tier supported by that model and aspect");
        await Eval("document.getElementById('count').value='3';document.getElementById('count').dispatchEvent(new Event('change',{bubbles:true}));");await Task.Delay(50);
        await Eval("document.getElementById('model').value='gemini-nano-banana-2.1';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Until("document.getElementById('model').value==='gemini-nano-banana-2.1' && document.getElementById('count').value==='2'");
        await Assert("document.getElementById('resolution').value==='auto' && !document.getElementById('baseUrl').disabled","Flowith to API routing restores the API quantity, size and active API settings");
        await Eval("document.getElementById('count').value='4';document.getElementById('count').dispatchEvent(new Event('change',{bubbles:true}));");await Task.Delay(50);
        await Eval("document.getElementById('model').value='flowith:matrix';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Until("document.getElementById('model').value==='flowith:matrix' && document.getElementById('count').value==='3'");
        await Assert("document.getElementById('resolution').value==='4k'","API to Flowith restores Flowith quantity and previously selected matrix size");
        await Eval("document.getElementById('resolution').add(new Option('Unsupported tier','1k'));document.getElementById('resolution').value='1k';document.getElementById('resolution').dispatchEvent(new Event('change',{bubbles:true}));");await Until("document.getElementById('status').textContent.includes('测试尺寸不支持')");
        await Assert("document.getElementById('resolution').value==='4k' && !document.getElementById('resolution').disabled","Failed resolution update restores the saved supported tier and unlocks the control");
        await Eval("document.getElementById('settings-open').click();document.getElementById('flowith-aspect').value='1:1';document.getElementById('flowith-aspect').dispatchEvent(new Event('change'));document.getElementById('flowith-size').value='1k';window.checkDone=false;aiFillFlowith.check().then(()=>checkDone=true);");await Until("window.checkDone");
        await Assert("document.getElementById('flowith-aspect').value==='1:1' && document.getElementById('flowith-size').value==='1k' && !document.getElementById('flowith-canvas')","Connection recheck preserves unsaved ratio and size without a fixed canvas control");
        await Eval("document.getElementById('settings-close').click();");
        await Eval("window.beforeRoute=document.getElementById('model').value;document.getElementById('model').add(new Option('Failed test model','flowith:fail'));document.getElementById('model').value='flowith:fail';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Until("document.getElementById('status').textContent.includes('测试路由失败')");
        await Assert("document.getElementById('model').value===window.beforeRoute && document.getElementById('count').value==='3'","Failed model routing rolls back to the prior channel and quantity");
        web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"生成中\",\"stage\":\"generate\",\"busy\":true,\"pending\":0}");await Until("document.getElementById('model').disabled");
        await Assert("document.getElementById('resolution').disabled && document.getElementById('count').disabled","Active task locks model, size and quantity routing");
        int beforeBusy=selectCalls.Count;await Eval("document.getElementById('model').value='gemini-nano-banana-2.1';document.getElementById('model').dispatchEvent(new Event('change',{bubbles:true}));");await Task.Delay(80);
        Check(selectCalls.Count==beforeBusy,"Busy model change never reaches the host");
        web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"就绪\",\"stage\":\"complete\",\"busy\":false,\"pending\":0}");await Until("!document.getElementById('model').disabled");
        await Assert("document.getElementById('model').value==='flowith:matrix' && uiErrors.length===0 && getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='14px'","Routing ends with controls restored and the accepted 14px UI intact");
        Check(loginCalls==0 && generateCalls==0,"Routing fixture performs no login or generation");
    }
}
'''
MOCK=r'''
        if(command=="flowith-state"){flowithStateCalls++;value=new{available=true,loggedIn=true,message="mock connected",canvasId="8a299634-7254-4efa-bb67-dd0c4c4e74ab",models=new[]{new{id="matrix",title="Nano Banana 2",supportedAspectRatios=new[]{"1:1","3:2"},supportedImageSizes=new[]{"1k","4k"},sizesByAspect=new System.Collections.Generic.Dictionary<string,string[]>{{"1:1",new[]{"1k","4k"}},{"3:2",new[]{"4k"}}}},new{id="second",title="Second model",supportedAspectRatios=new[]{"1:1","3:2"},supportedImageSizes=new[]{"1k","4k"},sizesByAspect=new System.Collections.Generic.Dictionary<string,string[]>{{"1:1",new[]{"1k","4k"}},{"3:2",new[]{"4k"}}}}}};}
        if(command=="flowith-settings"){var d=(System.Collections.Generic.Dictionary<string,object>)msg["data"];if(Json.Str(d,"flowithSize")=="1k" && Json.Str(flowithSaved,"flowithAspect")=="3:2"){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=false,error="测试尺寸不支持"}));return;}foreach(var kv in d)flowithSaved[kv.Key]=kv.Value;value=flowithSaved;}
        if(command=="select-model"){var d=(System.Collections.Generic.Dictionary<string,object>)msg["data"];string channel=Json.Str(d,"channel"),model=Json.Str(d,"model");selectCalls.Add((channel=="flowith"?"flowith:":"")+model);await Task.Delay(35);if(model=="fail"){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=false,error="测试路由失败"}));return;}flowithSaved=FlowithCowork.SelectModel(flowithSaved,channel,model,Json.Str(d,"count"),new[]{new FlowithModelInfo{id="matrix",supportsSizing=true,supportedAspectRatios=new[]{"1:1","3:2"},supportedImageSizes=new[]{"1k","4k"},sizesByAspect=new System.Collections.Generic.Dictionary<string,string[]>{{"1:1",new[]{"1k","4k"}},{"3:2",new[]{"4k"}}}}});value=flowithSaved;}
        if(command=="channel-count"){var d=(System.Collections.Generic.Dictionary<string,object>)msg["data"];flowithSaved[Json.Str(d,"channel")=="flowith"?"flowithCount":"apiCount"]=Json.Str(d,"count");value=flowithSaved;}
        if(command=="settings")flowithSaved=(System.Collections.Generic.Dictionary<string,object>)((System.Collections.Generic.Dictionary<string,object>)msg["data"])["settings"];
        if(command=="flowith-login")loginCalls++;
        if(command=="generate")generateCalls++;
'''
def transform(source):
    source=source.replace('using System;', 'using System;\nusing System.Linq;')
    source=source.replace('    async void Message(', '    System.Collections.Generic.Dictionary<string,object> flowithSaved;System.Collections.Generic.List<string> selectCalls=new System.Collections.Generic.List<string>();int flowithStateCalls,loginCalls,generateCalls;\n    async void Message(')
    source=source.replace('if(command=="init")value=new{settings=new{baseUrl="https://example.com/v1",imageModel="gemini-nano-banana-2.1",imageProtocol="gemini",resolution=resolution,colorPreset=colorPreset},models=ModelCatalog.Presets,panel=new{pinned=true},references=restoredReferences};','if(command=="init"){flowithSaved=new System.Collections.Generic.Dictionary<string,object>{{"baseUrl","https://example.com/v1"},{"imageModel","gemini-nano-banana-2.1"},{"imageProtocol","gemini"},{"resolution","auto"},{"colorPreset","none"},{"apiCount","2"},{"flowithCount","1"},{"flowithModel","matrix"},{"flowithAspect","auto"},{"flowithSize","1k"}};value=new{settings=flowithSaved,models=ModelCatalog.Presets,panel=new{pinned=true},references=restoredReferences};}')
    return source.replace('        if(command=="cancel")stopRequests++;',MOCK+'\n        if(command=="cancel")stopRequests++;')
if __name__=='__main__':fixture.run('flowith-ui-routing',Path(sys.argv[1]).resolve() if len(sys.argv)>1 else ROOT/'dist/AI-Fill',transform)
