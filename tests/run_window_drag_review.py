"""Targeted WebView pointer checks on a private, unswitched desktop."""
import shutil

import run_prompt_corner_review as fixture

ROOT = fixture.ROOT
fixture.OUT = ROOT / 'test-results/window-drag'

GESTURE = r'''
    async Task Drag(string selector, int dx, int dy){
        var point=Json.Object(await Eval("(()=>{const r=document.querySelector("+Json.Encode(selector)+").getBoundingClientRect();return{x:r.left+r.width/2,y:r.top+r.height/2}})()"));
        double x=Convert.ToDouble(point["x"]),y=Convert.ToDouble(point["y"]);
        await Pointer("mouseMoved",x,y,0);
        await Pointer("mousePressed",x,y,1);
        await Pointer("mouseMoved",x+dx,y+dy,1);
        await Pointer("mouseReleased",x+dx,y+dy,0);
        await Task.Delay(40);
    }
    Task<string> Pointer(string type,double x,double y,int buttons){
        return web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type,x,y,buttons,button=type=="mouseMoved"?"none":"left",clickCount=1}));
    }
}
'''

PREVIEW = r'''
        ClientSize=new Size(980,860);await Navigate("index.html");await Until("!!window.directionReview");
        await Eval("window.box=s=>document.querySelector(s).getBoundingClientRect();window.initial=box('#taskbar-anchor');");
        await Drag(".reference-line",36,-48);
        await Assert("Math.abs(box('#taskbar-anchor').x-initial.x-36)<1 && Math.abs(box('#taskbar-anchor').y-initial.y+48)<1", "Expanded taskbar follows a drag from an empty row");
        await Eval("initial=box('#taskbar-anchor')");await Drag(".reference-line",-30,20);
        await Assert("Math.abs(box('#taskbar-anchor').x-initial.x+30)<1", "A second drag reverses direction immediately");
        await Eval("initial=box('#taskbar-anchor');document.getElementById('pin').click()");await Drag(".reference-line",44,-48);
        await Assert("box('#taskbar-anchor').x===initial.x && !document.documentElement.classList.contains('window-drag-active')", "Pinned taskbar cannot be dragged");
        await Eval("document.getElementById('pin').click()");await Drag("#prompt",18,0);
        await Assert("box('#taskbar-anchor').x===initial.x && document.activeElement.id==='prompt'", "Text selection keeps prompt focus and leaves the taskbar in place");
        await Drag(".thumb",15,8);
        await Assert("box('#taskbar-anchor').x===initial.x && box('#taskbar-anchor').y===initial.y", "Reference thumbnails keep their own drag behavior");
        await Mouse("#quantity",true);await Assert("!document.getElementById('options').hidden", "Quantity menu still opens via its button");
        await Eval("directionReview.show('settings');initial=box('.settings-window')");await Drag(".settings-window .window-head",-12,-16);
        await Assert("box('.settings-window').x<initial.x && box('.settings-window').y<initial.y", "Settings title moves the whole panel");
        await Eval("directionReview.show('chat');initial=box('.chat-window')");await Drag(".chat-main .window-head",14,-12);
        await Assert("box('.chat-window').x>initial.x && box('.chat-window').y<initial.y", "Chat title moves its preview window");
        await Eval("directionReview.show('properties');initial=box('.properties-window')");await Drag(".properties-window .window-head",26,-14);
        await Assert("box('.properties-window').x>initial.x && box('.properties-window').y<initial.y", "Properties title moves its preview window");
        await Eval("directionReview.show('taskbar');document.getElementById('collapse').click()");await Task.Delay(200);
        await Eval("(()=>{const edge=document.createElement('span');edge.id='test-point';edge.style.cssText='position:fixed;pointer-events:none;top:'+(box(\"#taskbar\").top+2)+'px;left:'+box('#taskbar').x+'px;width:'+box('#taskbar').width+'px';document.body.append(edge);initial=box('#taskbar-anchor');})()");
        await Drag("#test-point",52,-28);
        await Assert("box('#taskbar-anchor').x>initial.x && directionReview.compact", "Dragging the compact shell does not expand it");
        ClientSize=new Size(460,420);await Task.Delay(60);
        await Assert("box('#taskbar-anchor').left>=0 && box('#taskbar-anchor').right<=innerWidth && box('#taskbar-anchor').bottom<=innerHeight", "A moved taskbar stays inside a narrower viewport");
        await Assert("uiErrors.length===0 && directionReview.networkSubmissions===0", "No page errors or live requests in preview");
    }
'''

PLUGIN = r'''
        ClientSize=new Size(820,264);await Navigate("index.html");await Until("!!document.querySelector('.composer-top') && document.getElementById('pin').getAttribute('aria-pressed')==='true'");
        await Drag(".composer-top",32,12);Check(dragRequests==0,"Pinned host has no drag command from blank space");
        await Mouse("#pin",true);await Until("document.getElementById('pin').getAttribute('aria-pressed')==='false'");
        await Drag(".composer-top",2,1);Check(dragRequests==0,"Small pointer movement sends no command");
        double pressX=double.Parse(await Eval("document.querySelector('.composer-top').getBoundingClientRect().left + document.querySelector('.composer-top').getBoundingClientRect().width/2"),System.Globalization.CultureInfo.InvariantCulture);
        await Drag(".composer-top",32,12);Check(dragRequests==1 && Math.Abs(Convert.ToDouble(lastDrag["x"])-pressX)<1 && Convert.ToInt32(lastDrag["width"])==820,"Expanded blank space sends one native drag command with the original press geometry");
        await Drag("#prompt",18,0);Check(dragRequests==1,"Editing prompt does not drag the host");
        await Drag("#taskbar-resize",-18,0);Check(dragRequests==1 && resizeEdge=="e","Resize handle still sends resize only");
        await Mouse("#settings-open",true);await Until("!document.getElementById('settings').hidden");
        await Drag(".settings-heading",32,12);Check(dragRequests==2,"Settings heading sends a native drag command");
        await Drag("#baseUrl",18,0);Check(dragRequests==2,"Settings input does not drag the host");
        await Eval("document.getElementById('settings-close').click()");await Until("document.getElementById('settings').hidden");
        restFullSize=ClientSize;ClientSize=new Size(500,40);web.CoreWebView2.PostWebMessageAsJson("{\"taskbarResting\":true}");await Until("window.aiFillResting.active()");
        await Eval("(()=>{const r=document.getElementById('taskbar-rest-bar').getBoundingClientRect(),e=document.createElement('span');e.id='test-point';e.style.cssText='position:fixed;pointer-events:none;top:'+(r.top+2)+'px;left:'+r.x+'px;width:'+r.width+'px';document.body.append(e);})()");
        await Drag("#test-point",24,3);Check(dragRequests==3,"Compact blank space sends a native drag command");
        await Assert("window.aiFillResting.active()", "Compact blank-space drag leaves the editor collapsed");
        await Mouse("#prompt",true,true);await Until("!window.aiFillResting.active() && document.activeElement.id==='prompt'");
        Check(dragRequests==3,"Compact prompt click still expands and focuses without dragging");
        await Assert("uiErrors.length===0", "Production taskbar entry has no script errors");
    }
'''


def mock_drag(source):
    source = source.replace('int propertiesRequests;', 'int propertiesRequests,dragRequests; System.Collections.Generic.Dictionary<string,object> lastDrag;')
    return source.replace('if(command=="cancel")', '''
        if(command=="pin")value=new{pinned=false};
        if(command=="drag"){dragRequests++;lastDrag=(System.Collections.Generic.Dictionary<string,object>)msg["data"];}
        if(command=="cancel")''')


if __name__ == '__main__':
    preview_app = ROOT / 'build/direction-r1/app'
    plugin_app = fixture.OUT / 'plugin'
    plugin_app.mkdir(parents=True, exist_ok=True)
    for binary in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
        shutil.copy2(preview_app / binary, plugin_app / binary)
    shutil.copytree(ROOT / 'web', plugin_app / 'web', dirs_exist_ok=True)
    fixture.AUDIT = PREVIEW + GESTURE
    fixture.run('preview', preview_app)
    fixture.AUDIT = PLUGIN + GESTURE
    fixture.run('plugin', plugin_app, mock_drag)
