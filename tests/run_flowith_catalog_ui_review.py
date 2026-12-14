"""Focused catalogue visibility/unbound-account check on an unswitched private desktop."""
from pathlib import Path
import run_prompt_corner_review as fixture
import run_flowith_ui_review as routing

ROOT=Path(__file__).resolve().parents[1]
fixture.OUT=ROOT/'test-results/flowith-catalog-ui'
fixture.OUT.mkdir(parents=True,exist_ok=True)
fixture.AUDIT=r'''
        await Navigate("index.html");
        await Until("window.aiFillFlowith && window.aiFillChannelBridge && aiFillFlowith.models().length===2");
        await Assert("Array.from(document.getElementById('model').options).some(o=>o.value==='flowith:matrix' && o.parentElement.label==='Flowith')","Flowith models appear in the primary selector during API startup");
        Check(flowithSaved!=null && !flowithSaved.ContainsKey("flowithCanvas"),"Reading the connected account never binds its current canvas");
        await Assert("!document.getElementById('flowith-canvas') && !Object.hasOwn(aiFillFlowith.save({...aiFillChannelBridge.settings()}),'flowithCanvas')","Settings have no fixed canvas entry or saved binding");
        failFlowithCatalog=true;
        await Eval("window.catalogDone=false;aiFillFlowith.check().then(()=>catalogDone=true);");await Until("window.catalogDone");
        await Assert("document.getElementById('status').textContent.includes('测试连接不可用') && document.getElementById('flowith-state').textContent.includes('测试连接不可用')","Connection/catalogue failures are visible on the taskbar and settings");
        failFlowithCatalog=false;int beforeRecovery=flowithStateCalls;
        await Eval("window.originalDateNow=Date.now;Date.now=()=>originalDateNow()+31000;document.dispatchEvent(new CustomEvent('channel-menu-viewport-change',{detail:{modelMenuViewportOpen:true}}));document.dispatchEvent(new CustomEvent('channel-menu-viewport-change',{detail:{modelMenuViewportOpen:true}}));");
        await Until("aiFillFlowith.connectionState().phase==='ready'");
        Check(flowithStateCalls==beforeRecovery+1,"Reopening the menu after network recovery refreshes only one read-only catalogue request");
        await Eval("Date.now=originalDateNow;window.parallelChecksDone=false;Promise.all([aiFillFlowith.check(),aiFillFlowith.check()]).then(()=>parallelChecksDone=true)");
        await Until("window.parallelChecksDone");
        Check(flowithStateCalls==beforeRecovery+2,"Concurrent catalogue checks share a single in-flight read");
        await Assert("uiErrors.length===0 && getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='14px'","Focused update preserves the 14px accepted editor without script errors");
        Check(loginCalls==0 && generateCalls==0,"Fixture performs no login or image submission");
    }
}
'''

def transform(source):
    source=routing.transform(source)
    source=source.replace('int flowithStateCalls,loginCalls,generateCalls;', 'int flowithStateCalls,loginCalls,generateCalls;bool failFlowithCatalog;')
    source=source.replace('if(command=="flowith-state"){flowithStateCalls++;', 'if(command=="flowith-state"){if(failFlowithCatalog){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=false,error="测试连接不可用"}));return;}flowithStateCalls++;')
    return source

if __name__=='__main__':fixture.run('catalogue-account-only',ROOT/'dist/AI-Fill',transform)
